using System.Numerics;

namespace Marionette.Demo;

/// <summary>Scripted gesture sequence used by --showcase and for verification runs.</summary>
public sealed class Showcase
{
    private sealed record Step(string Kind, string Name = "", Vector3? Target = null, float Wait = 0.1f);

    private static readonly Step[] Steps =
    {
        new("run", "wave", null, 3.0f),
        new("run", "point", new Vector3(0.85f, 1.55f, 0.9f), 3.0f),
        new("run", "grab", null, 2.4f),
        new("run", "thumbsup", null, 2.6f),
        new("run", "nod", null, 2.4f),
        new("run", "shake", null, 2.4f),
        new("run", "shrug", null, 2.2f),
        new("run", "clap", null, 2.8f),
        new("run", "jump", null, 1.8f),
        new("run", "look", new Vector3(-1.6f, 1.2f, 1.1f), 2.2f),
        new("run", "sit", null, 4.5f),
        new("run", "stand", null, 2.4f),
        new("run", "dance", null, 6.0f),
        new("stop", "dance", null, 0.8f),
        new("run", "reset", null, 1.4f),
    };

    private int _index = -1;
    private float _timer;

    public void Update(RigController rig, float dt)
    {
        _timer += dt;
        if (_timer < Steps[_index < 0 ? 0 : _index].Wait) return;
        _timer = 0f;
        _index = (_index + 1) % Steps.Length;
        var step = Steps[_index];
        switch (step.Kind)
        {
            case "run":
                rig.Intents.Run(step.Name, step.Target is { } t ? new IntentOptions { Target = t } : null);
                break;
            case "stop":
                rig.Intents.Stop(step.Name);
                break;
        }
    }
}
