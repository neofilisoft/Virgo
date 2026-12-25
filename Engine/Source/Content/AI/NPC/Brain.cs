using Microsoft.Xna.Framework;
using Virgo.AI.Navigation;

namespace Virgo.AI.NPC;

public enum NPCGoal { Idle, Patrol, Follow, Flee, Investigate }
public sealed class NPCBrain
{
    public NPCGoal Goal { get; private set; }
    public Vector3 Position { get; private set; }
    public float Speed { get; set; } = 2f;
    public IReadOnlyList<Vector3> Route => _route;
    private readonly List<Vector3> _route = [];
    private int _next;
    public NPCBrain(Vector3 position) => Position = position;
    public void SetGoal(NPCGoal goal, Vector3 target, NavMesh mesh)
    {
        Goal=goal; _route.Clear(); _route.AddRange(mesh.FindPath(Position,target)); _next=_route.Count>1?1:0;
    }
    public void Update(float dt)
    {
        if (dt < 0) throw new ArgumentOutOfRangeException(nameof(dt));
        if (_next >= _route.Count) return;
        var target=_route[_next]; var delta=target-Position; var step=Speed*dt;
        if(delta.Length()<=step){Position=target;_next++;} else if(delta.LengthSquared()>0) Position+=Vector3.Normalize(delta)*step;
    }
}
