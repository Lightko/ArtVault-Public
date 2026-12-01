using ArtVault.Application.Paths;
using ArtVault.Domain;
using ArtVault.Migration;

var command = args.Length > 0 ? args[0] : "help";
var nativeRoot = FindNativeRoot();
var projectsRoot = Directory.GetParent(nativeRoot)!.FullName;
var stage3Root = Path.Combine(nativeRoot, "artifacts", "stage3-data");

Console.WriteLine($"Native root: {nativeRoot}");
Console.WriteLine($"Command: {command}");

if (command is "snapshot-import" or "import")
{
    var report = await Stage3SnapshotImporter.RunAsync(
        projectsRoot,
        stage3Root,
        force: args.Contains("--force", StringComparer.OrdinalIgnoreCase),
        CancellationToken.None).ConfigureAwait(false);

    var reportPath = Path.Combine(nativeRoot, "docs", "STAGE3_DATA_SNAPSHOT.md");
    await File.WriteAllTextAsync(reportPath, report.ToMarkdown()).ConfigureAwait(false);
    Console.WriteLine($"Report written: {reportPath}");
    Console.WriteLine(report.SummaryLine());
    return 0;
}

if (command is "preflight" or "production-preflight")
{
    var originalsRoot = ResolveOriginalsRoot(args);
    var auditRoot = GetArg(args, "--audit-root") ?? projectsRoot;
    var localApp = Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);

    Console.WriteLine($"Originals root: {originalsRoot}");
    Console.WriteLine($"Audit root: {auditRoot}");

    var result = await ProductionMigrationPreflight.RunAsync(
        originalsRoot,
        auditRoot,
        localApp,
        CancellationToken.None).ConfigureAwait(false);

    var outPath = Path.Combine(nativeRoot, "docs", "PRODUCTION_MIGRATION_PREFLIGHT.md");
    await File.WriteAllTextAsync(outPath, result.Markdown).ConfigureAwait(false);
    Console.WriteLine($"Preflight written: {outPath}");
    Console.WriteLine(result.CanProceed ? "DECISION: GO" : "DECISION: STOP");
    foreach (var r in result.StopReasons)
        Console.WriteLine(" - " + r);
    return result.CanProceed ? 0 : 2;
}

if (command is "dry-run" or "--dry-run")
{
    var opt = BuildProdOptions(nativeRoot, args);
    var report = await ProductionMigrator.DryRunAsync(opt).ConfigureAwait(false);
    var path = Path.Combine(nativeRoot, "docs", "PRODUCTION_MIGRATION_REPORT.md");
    await File.WriteAllTextAsync(path, report.Markdown).ConfigureAwait(false);
    Console.WriteLine(report.Markdown);
    Console.WriteLine(report.Ok ? "DRY-RUN OK" : "DRY-RUN FAILED");
    return report.Ok ? 0 : 1;
}

if (command is "apply" or "--apply")
{
    var opt = BuildProdOptions(nativeRoot, args);
    opt = new ProductionMigrator.Options
    {
        NativeRoot = opt.NativeRoot,
        SourcesByProfileKey = opt.SourcesByProfileKey,
        LocalAppData = opt.LocalAppData,
        ForceOverwriteCompleted = args.Contains("--force", StringComparer.OrdinalIgnoreCase)
    };
    var report = await ProductionMigrator.ApplyAsync(opt).ConfigureAwait(false);
    var path = Path.Combine(nativeRoot, "docs", "PRODUCTION_MIGRATION_REPORT.md");
    await File.WriteAllTextAsync(path, report.Markdown).ConfigureAwait(false);
    Console.WriteLine(report.Markdown);
    if (!string.IsNullOrEmpty(report.BackupRoot))
        Console.WriteLine("Backup: " + report.BackupRoot);
    Console.WriteLine(report.Ok ? "APPLY OK" : "APPLY FAILED");
    return report.Ok ? 0 : 1;
}

if (command is "verify" or "--verify")
{
    var opt = BuildProdOptions(nativeRoot, args);
    var report = await ProductionMigrator.VerifyAsync(opt).ConfigureAwait(false);
    var path = Path.Combine(nativeRoot, "docs", "PRODUCTION_VERIFICATION.md");
    await File.WriteAllTextAsync(path, report.Markdown).ConfigureAwait(false);
    Console.WriteLine(report.Markdown);
    Console.WriteLine(report.Ok ? "VERIFY OK" : "VERIFY FAILED");
    return report.Ok ? 0 : 1;
}

if (command is "rollback" or "--rollback")
{
    var backup = GetArg(args, "--backup");
    if (string.IsNullOrWhiteSpace(backup) || !Directory.Exists(backup))
    {
        Console.Error.WriteLine("Pass --backup <path> to production-migration-backups/<timestamp>");
        return 1;
    }
    var opt = BuildProdOptions(nativeRoot, args);
    var report = await ProductionMigrator.RollbackAsync(opt, backup).ConfigureAwait(false);
    Console.WriteLine(report.Markdown);
    return report.Ok ? 0 : 1;
}

if (command is "resume" or "--resume")
{
    // Resume unfinished profiles only (no migration-complete.json). Never force-overwrite completed ones.
    var opt = BuildProdOptions(nativeRoot, args);
    opt = new ProductionMigrator.Options
    {
        NativeRoot = opt.NativeRoot,
        SourcesByProfileKey = opt.SourcesByProfileKey,
        LocalAppData = opt.LocalAppData,
        ForceOverwriteCompleted = false
    };
    var report = await ProductionMigrator.ApplyAsync(opt).ConfigureAwait(false);
    Console.WriteLine(report.Markdown);
    return report.Ok ? 0 : 1;
}

if (command == "print-root")
{
    Console.WriteLine(new SystemAppDataRootProvider().GetAppRoot(AppKind.ArtVault));
    return 0;
}

Console.Error.WriteLine("""
Usage:
  ArtVault.Migration preflight [--originals-root <path>] [--audit-root <path>]
  ArtVault.Migration dry-run
  ArtVault.Migration apply [--force]
  ArtVault.Migration resume
  ArtVault.Migration verify
  ArtVault.Migration rollback --backup <path>
  ArtVault.Migration snapshot-import [--force]
""");
return 1;

static ProductionMigrator.Options BuildProdOptions(string nativeRoot, string[] args)
{
    var originals = ResolveOriginalsRoot(args);
    // Prefer originals (preflight SoT); allow override via --source-classic etc.
    var sources = new Dictionary<string, string>(StringComparer.Ordinal)
    {
        ["Classic"] = GetArg(args, "--source-classic") ?? Path.Combine(originals, "ArtVault"),
        ["Mode18"] = GetArg(args, "--source-18") ?? Path.Combine(originals, "ArtVault_18"),
    };
    var local = GetArg(args, "--local-app-data")
                ?? Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData);
    return new ProductionMigrator.Options
    {
        NativeRoot = nativeRoot,
        SourcesByProfileKey = sources,
        LocalAppData = local
    };
}

static string FindNativeRoot()
{
    var dir = new DirectoryInfo(AppContext.BaseDirectory);
    for (var i = 0; i < 10 && dir is not null; i++, dir = dir.Parent)
    {
        if (File.Exists(Path.Combine(dir.FullName, "ArtVault.sln")))
            return dir.FullName;
    }
    return Path.GetFullPath(Directory.GetCurrentDirectory());
}

static string? GetArg(string[] args, string name)
{
    for (var i = 0; i < args.Length - 1; i++)
        if (string.Equals(args[i], name, StringComparison.OrdinalIgnoreCase))
            return args[i + 1];
    return null;
}

static string ResolveOriginalsRoot(string[] args)
{
    var explicitRoot = GetArg(args, "--originals-root");
    if (!string.IsNullOrWhiteSpace(explicitRoot) && Directory.Exists(explicitRoot))
        return explicitRoot;

    var candidate = Path.Combine(
        Environment.GetFolderPath(Environment.SpecialFolder.DesktopDirectory),
        "All info", "Info", "Для себя", "Инструменты");
    if (Directory.Exists(Path.Combine(candidate, "ArtVault")))
        return candidate;

    throw new DirectoryNotFoundException("Originals root not found. Pass --originals-root.");
}
