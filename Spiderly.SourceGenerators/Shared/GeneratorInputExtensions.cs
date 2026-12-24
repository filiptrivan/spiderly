using Microsoft.CodeAnalysis;
using Spiderly.SourceGenerators.Models;
using System.IO;
using System.Linq;

namespace Spiderly.SourceGenerators.Shared
{
    /// <summary>
    /// Reads the generator's inputs: the calling project's path, its root and its <c>.spiderly/config.json</c>.
    /// </summary>
    public static class GeneratorInputExtensions
    {
        /// <summary>Gets the file path the source generator was called from.</summary>
        /// <param name="context">The context of the Generator's Execute method.</param>
        /// <returns>The file path the generator was called from.</returns>
        public static IncrementalValueProvider<string> GetCallingPath(this IncrementalGeneratorInitializationContext context)
        {
            return context.AnalyzerConfigOptionsProvider
                .Select((provider, _) =>
                {
                    // Invariant: MSBuild always supplies build_property.projectdir for a project build, so
                    // the null branch is unreachable outside a broken host. Deliberately not guarded — there
                    // is no recovery (every consumer needs a real path), and a fault here now surfaces as
                    // SPIDERLY024 naming the generator rather than as an opaque CS8785.
                    return provider.GlobalOptions.TryGetValue("build_property.projectdir", out var result)
                        ? result!
                        : null!;
                });
        }

        /// <summary>Gets the parsed .spiderly/config.json configuration.</summary>
        /// <param name="context">The context of the Generator's initialization.</param>
        /// <returns>The parsed <see cref="SpiderlyConfig"/> instance.</returns>
        public static IncrementalValueProvider<SpiderlyConfig> GetSpiderlyConfig(this IncrementalGeneratorInitializationContext context)
        {
            return context.AdditionalTextsProvider
                .Where(file => file.Path.Replace('\\', '/').EndsWith(".spiderly/config.json"))
                .Select((text, cancellationToken) => text.GetText(cancellationToken)?.ToString() ?? string.Empty)
                .Collect()
                // FirstOrDefault() on an empty ImmutableArray<string> yields null; SpiderlyConfig.Parse
                // already treats null/whitespace/empty identically (returns a default SpiderlyConfig).
                .Select((texts, _) => SpiderlyConfig.Parse(texts.FirstOrDefault() ?? string.Empty));
        }

        public static string GetRootPath(this string callingProjectDirectory, string backendFolderName = "Backend")
        {
            DirectoryInfo dir = new DirectoryInfo(callingProjectDirectory);

            while (dir != null && dir.Name != backendFolderName)
            {
                dir = dir.Parent;
            }

            if (dir == null)
            {
                throw SpiderlyDiagnostics.Create(
                    SpiderlyDiagnostics.BackendFolderNotFound,
                    null,
                    backendFolderName, callingProjectDirectory);
            }

            // Invariant: the located "Backend" directory always has a parent — it would have to BE a
            // filesystem root for this to be null, which no project layout produces. Deliberately not
            // guarded: there is no meaningful recovery, and a fault now surfaces as SPIDERLY024.
            return dir.Parent?.FullName!;
        }
    }
}
