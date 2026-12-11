using Robust.Shared.GameObjects;

namespace Content.Server.Imperial.Medieval.MiniBoss;

/// <summary>
/// Заставляет снаряд полностью игнорировать столкновения со всем, кроме мобов.
/// </summary>
[RegisterComponent, Access(typeof(IgnoreWallsSystem))]
public sealed partial class IgnoreWallsComponent : Component
{
    /// <summary>
    /// Слои, с которыми снаряд ДОЛЖЕН сталкиваться (по умолчанию — только мобы).
    /// </summary>
    [DataField]
    public int AllowedMask = (int) Content.Shared.Physics.CollisionGroup.MidImpassable;
}