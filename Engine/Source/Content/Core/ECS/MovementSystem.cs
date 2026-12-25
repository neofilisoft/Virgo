namespace Virgo.Core.ECS;

public sealed class MovementSystem
{
    public void Update(World world, float dt) => world.ForEach<Transform3D, Velocity3D>((Entity _, ref Transform3D transform, ref Velocity3D velocity) =>
        transform.Position += velocity.Value * dt);
}
