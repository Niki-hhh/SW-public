using System.Numerics;
using Content.Shared.Maps;
using Content.Shared.Physics;
using Robust.Shared.Map;
using Robust.Shared.Map.Components;
using Robust.Shared.Prototypes;
using Robust.Shared.Timing;
using Robust.Shared.Physics.Components;
using Robust.Shared.Physics.Systems;

namespace Content.Server.Imperial.Medieval.TeleportToOpenArea;

public sealed class TeleportToOpenAreaSystem : EntitySystem
{
    [Dependency] private readonly SharedTransformSystem _transform = default!;
    [Dependency] private readonly SharedMapSystem _mapSystem = default!;
    [Dependency] private readonly TurfSystem _turf = default!;
    [Dependency] private readonly IMapManager _mapManager = default!;
    [Dependency] private readonly SharedPhysicsSystem _physics = default!;

    private static readonly Vector2i[] BfsDirections =
    {
        new(1, 0), new(-1, 0), new(0, 1), new(0, -1),
    };

    public override void Initialize()
    {
        base.Initialize();
        SubscribeLocalEvent<TeleportToOpenAreaComponent, MapInitEvent>(OnMapInit);
    }

    private void OnMapInit(Entity<TeleportToOpenAreaComponent> ent, ref MapInitEvent args)
    {
        Timer.Spawn(TimeSpan.Zero, () =>
        {
            if (Deleted(ent.Owner))
                return;
            Teleport(ent);
        });
    }

    private void Teleport(Entity<TeleportToOpenAreaComponent> ent)
    {
        var comp = ent.Comp;
        var xform = Transform(ent.Owner);
        var spawnPos = _transform.GetWorldPosition(xform);
        var mapId = xform.MapID;

        EntityUid gridUid = default;
        MapGridComponent? grid = null;
        Vector2 searchCenterPos;

        // 1. Поиск грида
        if (_mapManager.TryFindGridAt(new MapCoordinates(spawnPos, mapId), out var foundGrid, out var foundGridComp))
        {
            gridUid = foundGrid;
            grid = foundGridComp;
            searchCenterPos = spawnPos;
        }
        else
        {
            if (!comp.RequireGrid)
            {
                if (comp.WarnIfNoTile)
                    Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no grid at spawn position.");
                return;
            }

            var gridQuery = EntityQueryEnumerator<MapGridComponent, TransformComponent>();
            var bestDist = float.MaxValue;

            while (gridQuery.MoveNext(out var gUid, out var gComp, out var gXform))
            {
                if (gXform.MapID != mapId)
                    continue;

                var gPos = _transform.GetWorldPosition(gXform);
                var dist = (gPos - spawnPos).LengthSquared();
                if (dist < bestDist)
                {
                    bestDist = dist;
                    gridUid = gUid;
                    grid = gComp;
                }
            }

            if (grid == null)
            {
                if (comp.WarnIfNoTile)
                    Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no grid found on map.");
                return;
            }

            searchCenterPos = spawnPos;
        }

        // Если сетка не найдена (защита от null)
        if (grid == null)
            return;

        var gridXform = Transform(gridUid);
        var tileSize = grid.TileSize;

        // 2. Перевод в локальные координаты грида
        var (gridWorldPos, gridWorldRot) = _transform.GetWorldPositionRotation(gridXform);
        var localPos = (-gridWorldRot).RotateVec(searchCenterPos - gridWorldPos);

        var centerTile = new Vector2i(
            (int) MathF.Floor(localPos.X / tileSize),
            (int) MathF.Floor(localPos.Y / tileSize));

        var searchRadiusTiles = (int) MathF.Ceiling(comp.SearchRadius);

        var blockCache = new Dictionary<Vector2i, bool>();

        bool IsBlocked(Vector2i indices)
        {
            if (blockCache.TryGetValue(indices, out var cached))
                return cached;

            bool blocked;
            if (!_mapSystem.TryGetTileRef(gridUid, grid, indices, out var tileRef))
            {
                blocked = true;
            }
            else if (_turf.IsSpace(tileRef))
            {
                blocked = true;
            }
            else
            {
                blocked = _turf.IsTileBlocked(tileRef, comp.CollisionMask);
            }

            blockCache[indices] = blocked;
            return blocked;
        }

        bool IsAreaClear(Vector2i indices)
        {
            var r = comp.MinClearance;
            for (var dx = -r; dx <= r; dx++)
            {
                for (var dy = -r; dy <= r; dy++)
                {
                    if (IsBlocked(new Vector2i(indices.X + dx, indices.Y + dy)))
                        return false;
                }
            }
            return true;
        }

        // 3. BFS
        var visited = new HashSet<Vector2i> { centerTile };
        var queue = new Queue<Vector2i>();
        queue.Enqueue(centerTile);

        Vector2i? chosen = null;

        while (queue.Count > 0)
        {
            var current = queue.Dequeue();

            var dx = current.X - centerTile.X;
            var dy = current.Y - centerTile.Y;
            if (dx * dx + dy * dy > searchRadiusTiles * searchRadiusTiles)
                continue;

            if (!IsBlocked(current) && IsAreaClear(current))
            {
                chosen = current;
                break;
            }

            foreach (var dir in BfsDirections)
            {
                var next = new Vector2i(current.X + dir.X, current.Y + dir.Y);
                if (visited.Add(next))
                    queue.Enqueue(next);
            }
        }

        // 4. Обработка результата BFS
        if (chosen is not { } chosenTile)
        {
            if (comp.WarnIfNoTile)
                Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: no valid open area found within {comp.SearchRadius} tiles.");

            if (!comp.FallbackToSpawn)
                QueueDel(ent.Owner);
            return;
        }

        if (!_mapSystem.TryGetTileRef(gridUid, grid, chosenTile, out var chosenRef))
        {
            if (comp.WarnIfNoTile)
                Log.Warning($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: chosen tile ref is invalid.");
            return;
        }

        var targetCoords = _turf.GetTileCenter(chosenRef);

        // 5. Телепортация (с эффектом или без)
        if (comp.TeleportEffectProto == null)
        {
            _transform.SetCoordinates(ent.Owner, targetCoords);
            Log.Debug($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: teleported instantly to {targetCoords}.");
            return;
        }

        // ЛОГИКА С ЭФФЕКТОМ
        var originalCoords = _transform.GetMapCoordinates(ent.Owner);
        
        // Скрываем моба в nullspace
        _transform.DetachEntity(ent.Owner, xform);

        // Спавним эффект на старом месте
        var effect = Spawn(comp.TeleportEffectProto, originalCoords);

        // Считаем дистанцию и направление
        var targetMapCoords = _transform.ToMapCoordinates(targetCoords);
        var direction = targetMapCoords.Position - originalCoords.Position;
        var distance = direction.Length();

        if (distance < 0.1f)
        {
            QueueDel(effect);
            _transform.SetCoordinates(ent.Owner, targetCoords);
            return;
        }

        direction = Vector2.Normalize(direction);

        // Задаём скорость
        if (TryComp<PhysicsComponent>(effect, out var physics))
        {
            _physics.SetLinearVelocity(effect, direction * comp.EffectSpeed);
            _physics.SetLinearDamping(effect, physics, 0f);
            _physics.SetAngularDamping(effect, physics, 0f);
        }

        var flyTime = distance / comp.EffectSpeed;
        flyTime = Math.Clamp(flyTime, comp.MinEffectDuration, comp.MaxEffectDuration);

        // Таймер завершения полёта
        Timer.Spawn(TimeSpan.FromSeconds(flyTime), () =>
        {
            if (!Deleted(effect))
                QueueDel(effect);

            if (Deleted(ent.Owner))
                return;

            _transform.SetCoordinates(ent.Owner, targetCoords);
            Log.Debug($"TeleportToOpenArea on {ToPrettyString(ent.Owner)}: teleported with effect to {targetCoords}.");
        });
    }
}