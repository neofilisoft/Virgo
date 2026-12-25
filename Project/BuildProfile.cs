namespace Virgo.Project;

public enum BuildOptimization { Managed, ReadyToRun, NativeAot }

/// <summary>Shipping choices. ReadyToRun reduces startup/JIT work; NativeAOT is an opt-in target that must be verified per backend and RID.</summary>
public sealed record BuildProfile(
    string Configuration,
    string RuntimeIdentifier,
    bool SelfContained = false,
    BuildOptimization Optimization = BuildOptimization.Managed,
    bool EnableTrimming = false)
{
    public string[] CreateArguments(string projectFile, string outputDirectory)
    {
        if (string.IsNullOrWhiteSpace(Configuration) || string.IsNullOrWhiteSpace(RuntimeIdentifier))
            throw new InvalidOperationException("Configuration and RuntimeIdentifier are required.");
        if (EnableTrimming && Optimization != BuildOptimization.NativeAot)
            throw new InvalidOperationException("Trimming is only enabled for explicit NativeAOT profiles until the project is annotated for trimming.");
        var args = new List<string>
        {
            "publish", Path.GetFullPath(projectFile), "--configuration", Configuration,
            "--runtime", RuntimeIdentifier, "--output", Path.GetFullPath(outputDirectory),
            "--self-contained", (SelfContained || Optimization == BuildOptimization.NativeAot) ? "true" : "false"
        };
        switch (Optimization)
        {
            case BuildOptimization.ReadyToRun: args.Add("-p:PublishReadyToRun=true"); break;
            case BuildOptimization.NativeAot: args.Add("-p:PublishAot=true"); break;
        }
        if (EnableTrimming) args.Add("-p:PublishTrimmed=true");
        return args.ToArray();
    }
}
