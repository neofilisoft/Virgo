using Microsoft.Xna.Framework;
using Virgo.AI.Navigation;
using Virgo.Runtime;

namespace Virgo.AI.NPC;

/// <summary>Engine system that advances registered NPC brains on the RuntimeHost fixed tick.</summary>
public sealed class NPCNavigationSystem : IVirgoSystem
{
    private readonly List<NPCBrain> _brains = [];
    public IReadOnlyList<NPCBrain> Brains => _brains;
    public void Initialize(RuntimeHost runtime) { }
    public void Update(RuntimeHost runtime, in FrameTime time)
    {
        foreach (var brain in _brains) brain.Update(time.DeltaSeconds);
    }
    public NPCBrain Spawn(Vector3 position, float speed = 2f)
    {
        var brain = new NPCBrain(position) { Speed = speed };
        _brains.Add(brain);
        return brain;
    }
    public bool Remove(NPCBrain brain) => _brains.Remove(brain);
    public bool SetGoal(NPCBrain brain, NavMesh navMesh, NPCGoal goal, Vector3 target)
    {
        if (!_brains.Contains(brain)) return false;
        brain.SetGoal(goal, target, navMesh);
        return brain.Route.Count > 0;
    }
}
