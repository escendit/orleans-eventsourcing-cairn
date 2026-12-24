// Licensed to the Escendit GmbH under one or more agreements.
// The Escendit GmbH licenses this file to you under the Apache License 2.0.

namespace Escendit.Orleans.EventSourcing.Cairn.Testing.Versioning;

using System.Reflection;
using System.Text.RegularExpressions;

/// <summary>
/// Reads the version of a package's assembly, to check that it's versioned after the Orleans version it's built
/// against (see Directory.Build.props).
/// </summary>
/// <remarks>
/// Linked as source into each unit test project that checks a package's version, and not compiled into
/// <c>Escendit.Orleans.EventSourcing.Cairn.Testing</c>: that library references the core package, which the relay's
/// test projects must not load.
/// </remarks>
internal static partial class PackageVersion
{
    /// <summary>
    /// Returns the version at the start of an assembly's informational version, without what follows it: a source
    /// revision after a '+' (ours), or a ". Commit Hash: ..." (Orleans).
    /// </summary>
    /// <param name="assembly">The assembly.</param>
    /// <returns>The version, or <see langword="null"/> when the assembly has no informational version that starts
    /// with one.</returns>
    public static string? Of(Assembly assembly)
    {
        var version = assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion;
        if (version is null)
        {
            return null;
        }

        var match = LeadingVersion().Match(version);
        return match.Success ? match.Value : null;
    }

    /// <summary>
    /// Returns whether a package version is the Orleans version, or a revision of it.
    /// </summary>
    /// <param name="packageVersion">The package version.</param>
    /// <param name="orleansVersion">The Orleans version.</param>
    /// <returns><see langword="true"/> for <c>10.4.2</c> or <c>10.4.2.1</c> against Orleans <c>10.4.2</c>.</returns>
    public static bool IsOrleansVersionOrARevisionOfIt(string packageVersion, string orleansVersion) =>
        packageVersion == orleansVersion || packageVersion.StartsWith(orleansVersion + ".", StringComparison.Ordinal);

    [GeneratedRegex(@"^[0-9]+(\.[0-9]+)*", RegexOptions.CultureInvariant)]
    private static partial Regex LeadingVersion();
}
