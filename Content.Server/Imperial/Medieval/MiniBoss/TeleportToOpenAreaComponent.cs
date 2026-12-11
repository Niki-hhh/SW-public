using Content.Shared.Physics;
using Robust.Shared.Prototypes;
using Robust.Shared.Serialization.TypeSerializers.Implementations.Custom.Prototype;

namespace Content.Server.Imperial.Medieval.TeleportToOpenArea;

[RegisterComponent, Access(typeof(TeleportToOpenAreaSystem))]
public sealed partial class TeleportToOpenAreaComponent : Component
{
    [DataField]
    public float SearchRadius = 20f;

    [DataField]
    public int MinClearance = 0;

    [DataField]
    public CollisionGroup CollisionMask = CollisionGroup.MobMask;

    [DataField]
    public bool RequireGrid = true;

    [DataField]
    public bool FallbackToSpawn = true;

    [DataField]
    public bool WarnIfNoTile = true;

    // НОВЫЕ ПОЛЯ ДЛЯ ЭФФЕКТА:
    /// <summary>
    /// Прототип снаряда/эффекта, который полетит к точке телепорта.
    /// Если null — телепорт мгновенный (как раньше).
    /// </summary>
    [DataField]
    public EntProtoId? TeleportEffectProto;

    /// <summary>
    /// Скорость полёта эффекта (в тайлах/сек).
    /// </summary>
    [DataField]
    public float EffectSpeed = 15f;

    /// <summary>
    /// Минимальное время полёта эффекта (в секундах).
    /// Если расстояние маленькое, эффект всё равно будет лететь столько времени.
    /// </summary>
    [DataField]
    public float MinEffectDuration = 0.3f;

    /// <summary>
    /// Максимальное время полёта эффекта (чтобы не ждать вечность, если точка далеко).
    /// </summary>
    [DataField]
    public float MaxEffectDuration = 2.0f;
}