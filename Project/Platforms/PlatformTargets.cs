namespace Virgo.Project.Platforms;

public enum VirgoPlatform { Windows, Linux, MacOS, Android, IOS, Web, Uwp }
public enum ShippingReadiness { FrameworkProjectPresent, TargetProjectRequired, BackendUnavailable }

public sealed record PlatformTarget(
    VirgoPlatform Platform,
    string RuntimeIdentifier,
    string DisplayName,
    ShippingReadiness Readiness,
    string Backend,
    string Detail);

/// <summary>Platform catalog based on Virgo's configured runtime dependency, not an assertion that every target was built.</summary>
public static class PlatformTargets
{
    private static readonly PlatformTarget[] Catalog =
    [
        new(VirgoPlatform.Windows, "win-x64", "Windows x64", ShippingReadiness.FrameworkProjectPresent, "MonoGame DesktopGL", "Configured framework target; publish has not been verified for this RID."),
        new(VirgoPlatform.Linux, "linux-x64", "Linux x64", ShippingReadiness.FrameworkProjectPresent, "MonoGame DesktopGL", "Configured framework target; publish has not been verified for this RID."),
        new(VirgoPlatform.MacOS, "osx-x64", "macOS x64", ShippingReadiness.FrameworkProjectPresent, "MonoGame DesktopGL", "Configured framework target; publish has not been verified for this RID."),
        new(VirgoPlatform.Android, "android-arm64", "Android arm64", ShippingReadiness.TargetProjectRequired, "Not configured", "Requires an Android target project, workload and platform lifecycle integration."),
        new(VirgoPlatform.IOS, "ios-arm64", "iOS arm64", ShippingReadiness.TargetProjectRequired, "Not configured", "Requires an iOS target project, workload, signing and platform lifecycle integration."),
        new(VirgoPlatform.Web, "browser-wasm", "WebAssembly", ShippingReadiness.BackendUnavailable, "Not configured", "Current Virgo project has no browser runtime target."),
        new(VirgoPlatform.Uwp, "win10-x64", "UWP", ShippingReadiness.BackendUnavailable, "Not configured", "Current Virgo project has no UWP target.")
    ];

    public static IReadOnlyList<PlatformTarget> All => Catalog;
    public static PlatformTarget Get(VirgoPlatform platform) => Catalog.FirstOrDefault(target => target.Platform == platform)
        ?? throw new ArgumentOutOfRangeException(nameof(platform));

    public static PlatformTarget RequireConfigured(VirgoPlatform platform)
    {
        var target = Get(platform);
        if (target.Readiness != ShippingReadiness.FrameworkProjectPresent)
            throw new PlatformNotSupportedException($"{target.DisplayName} cannot be published by the current Virgo project: {target.Detail}");
        return target;
    }
}
