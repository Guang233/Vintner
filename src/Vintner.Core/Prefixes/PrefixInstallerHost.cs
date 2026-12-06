using Vintner.Core.Installation;
using Vintner.Core.Tasks;

namespace Vintner.Core.Prefixes;

/// <summary>Runs Windows installers inside Wine prefixes (Linux).</summary>
public sealed class PrefixInstallerHost(PrefixService prefixes) : IInstallerHost
{
    public IInstallEnvironment CreateEnvironment(Prefix? prefix)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return new LazyPrefixEnvironment(prefix.Path);
    }

    public Task PrepareAsync(Prefix? prefix, ITaskContext context)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return prefixes.EnsureInitializedAsync(prefix, context);
    }

    public Task<int?> RunAsync(Prefix? prefix, string installer, ITaskContext context)
    {
        ArgumentNullException.ThrowIfNull(prefix);
        return prefixes.RunInstallerAsync(prefix, installer, context);
    }

    /// <summary>Resolves the real prefix directory (<c>pfx/</c> for direct Proton) on each use.</summary>
    private sealed class LazyPrefixEnvironment(string path) : IInstallEnvironment
    {
        private PrefixInstallEnvironment Current => new(PrefixLayout.WinePrefix(path) ?? path);

        public InstallSnapshot Capture() => Current.Capture();

        public string? ToHostPath(string windowsPath) => Current.ToHostPath(windowsPath);
    }
}
