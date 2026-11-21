using System.Collections.Generic;
using System.Linq;

namespace DataForge;

internal static class DataForgeConsoleCommands
{
    private const string WriteFullCommandName = "dataforge:full";
    private const string WriteReferenceCommandName = "dataforge:refer";

    private delegate bool WriteFull(out string path, out string error);
    private delegate bool WriteReference(out string path, out bool changed, out string error);

    private static readonly (string Scope, WriteFull? Full, WriteReference Reference, string Label)[] Targets =
    {
        ("item", ItemOverrideManager.TryWriteFullScaffoldConfigurationFile, ItemOverrideManager.TryRegenerateReferenceFile, "item"),
        ("recipe", RecipeOverrideManager.TryWriteFullScaffoldConfigurationFile, RecipeOverrideManager.TryRegenerateReferenceFile, "recipe"),
        ("effect", StatusEffectOverrideManager.TryWriteFullScaffoldConfigurationFile, StatusEffectOverrideManager.TryRegenerateReferenceFile, "effect"),
        ("piece", PieceOverrideManager.TryWriteFullScaffoldConfigurationFile, PieceOverrideManager.TryRegenerateReferenceFile, "piece"),
        ("hammerLayout", null, PieceOverrideManager.TryRegeneratePieceCategoryReferenceFile, "hammer layout"),
        ("material", null, MaterialReferenceWriter.TryRegenerateReferenceFile, "material")
    };

    private static readonly List<string> FullTabOptions = Targets.Where(t => t.Full != null).Select(t => t.Scope).Concat(new[] { "all" }).ToList();
    private static readonly List<string> ReferenceTabOptions = Targets.Select(t => t.Scope).Concat(new[] { "all" }).ToList();
    private static readonly string FullUsage = $"{WriteFullCommandName} [{string.Join("|", FullTabOptions)}]";
    private static readonly string ReferenceUsage = $"{WriteReferenceCommandName} [{string.Join("|", ReferenceTabOptions)}]";
    private static bool _registered;

    internal static void Register()
    {
        if (_registered)
        {
            return;
        }

        _registered = true;
        new Terminal.ConsoleCommand(
            WriteFullCommandName,
            $"Write DataForge full scaffold YAML files with explicit defaults. Usage: {FullUsage}",
            args => WriteFiles(args, full: true),
            optionsFetcher: () => FullTabOptions,
            onlyServer: true,
            remoteCommand: true,
            onlyAdmin: true);
        new Terminal.ConsoleCommand(
            WriteReferenceCommandName,
            $"Regenerate DataForge compact reference files. Usage: {ReferenceUsage}",
            args => WriteFiles(args, full: false),
            optionsFetcher: () => ReferenceTabOptions,
            onlyServer: true,
            remoteCommand: true,
            onlyAdmin: true);
    }

    private static void WriteFiles(Terminal.ConsoleEventArgs args, bool full)
    {
        string input = args.Length >= 2 ? (args[1] ?? "").Trim().ToLowerInvariant() : "";
        string scope = input switch
        {
            "" => "all",
            "items" => "item",
            "recipes" => "recipe",
            "effects" => "effect",
            "pieces" => "piece",
            "materials" => "material",
            "hammerlayout" => "hammerLayout",
            _ => input
        };

        bool matched = false;
        foreach (var target in Targets)
        {
            if ((scope != "all" && scope != target.Scope) || (full && target.Full == null))
            {
                continue;
            }

            matched = true;
            string message;
            if (full)
            {
                message = target.Full!(out string path, out string error)
                    ? $"Wrote {target.Label} full scaffold to {path}"
                    : error;
            }
            else if (target.Reference(out string path, out bool changed, out string error))
            {
                message = changed
                    ? $"Wrote {target.Label} reference to {path}"
                    : $"{target.Label} reference is already up to date at {path}";
            }
            else
            {
                message = error;
            }

            args.Context?.AddString(message);
        }

        if (!matched)
        {
            args.Context?.AddString($"Syntax: {(full ? FullUsage : ReferenceUsage)}");
        }
    }
}
