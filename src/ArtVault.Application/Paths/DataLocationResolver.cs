namespace ArtVault.Application.Paths;

using ArtVault.Domain;

/// <summary>Resolves ArtVault data roots.</summary>
public static class DataLocationResolver
{
    public sealed class Resolution
    {
        public required AppKind AppKind { get; init; }
        public required IAppDataRootProvider Provider { get; init; }
        public required BootstrapConfig Bootstrap { get; init; }
        public required DataLayoutMode Mode { get; init; }
        public string? DataRoot { get; init; }
        public string? WebView2UserDataFolder { get; init; }
        public string? UnavailableDataRoot { get; init; }
        public bool NeedsFirstRunPrompt { get; init; }
        public bool NeedsRelocationResume { get; init; }
        public string? PortableFlagPath { get; init; }
        public string? Error { get; init; }
    }

    public static string? FindPortableFlagNearExe(string? exeDirectory = null)
    {
        var dir = new DirectoryInfo(exeDirectory ?? AppContext.BaseDirectory);
        for (var i = 0; i < 3 && dir is not null; i++, dir = dir.Parent)
        {
            var flag = Path.Combine(dir.FullName, "portable.flag");
            if (File.Exists(flag))
                return flag;
        }
        return null;
    }

    public static Resolution Resolve(
        AppKind appKind,
        string? exeDirectory = null,
        bool allowDebugStageFallback = false)
    {
        _ = appKind; // ArtVault only
        appKind = AppKind.ArtVault;

        var env = ArtVaultIsolationRoots.TryGetDataRoot();
        if (!string.IsNullOrWhiteSpace(env))
        {
            var boot = BootstrapStore.TryLoad(appKind) ?? new BootstrapConfig();
            var root = env;
            IAppDataRootProvider provider;
            if (LooksLikeLegacyFlatStageRoot(root))
            {
                provider = new Stage3AppDataRootProvider(root);
            }
            else
            {
                var av = new ArtVaultCollectionDataRootProvider(root);
                av.EnsureDirectories();
                provider = av;
            }

            return new Resolution
            {
                AppKind = appKind,
                Provider = provider,
                Bootstrap = boot,
                Mode = DataLayoutMode.CollectionData,
                DataRoot = root,
                WebView2UserDataFolder = ResolveWebView2Folder(provider, appKind),
                NeedsFirstRunPrompt = false
            };
        }

        if (allowDebugStageFallback)
        {
            var near = Stage3AppDataRootProvider.DefaultRootNearNative();
            var artifactsDir = Path.GetDirectoryName(near);
            if (!string.IsNullOrWhiteSpace(artifactsDir))
            {
                var stage4 = Path.Combine(artifactsDir, "stage4-data");
                if (Directory.Exists(Path.Combine(stage4, "Classic")))
                {
                    var boot = BootstrapStore.TryLoad(appKind) ?? new BootstrapConfig();
                    return new Resolution
                    {
                        AppKind = appKind,
                        Provider = new Stage3AppDataRootProvider(Path.GetFullPath(stage4)),
                        Bootstrap = boot,
                        Mode = DataLayoutMode.CollectionData,
                        DataRoot = Path.GetFullPath(stage4),
                        NeedsFirstRunPrompt = false
                    };
                }
            }
        }

        var portableFlag = FindPortableFlagNearExe(exeDirectory);
        if (portableFlag is not null)
        {
            var portableRoot = Path.GetDirectoryName(portableFlag)!;
            var data = ArtVaultCollectionDataRootProvider.ResolveFromParent(portableRoot);
            var validation = DataPathValidator.Validate(data);
            var provider = new ArtVaultCollectionDataRootProvider(data);
            if (!validation.Ok)
            {
                return new Resolution
                {
                    AppKind = appKind,
                    Provider = provider,
                    Bootstrap = new BootstrapConfig { LayoutMode = DataLayoutMode.Portable, DataRoot = data },
                    Mode = DataLayoutMode.Portable,
                    DataRoot = data,
                    PortableFlagPath = portableFlag,
                    UnavailableDataRoot = data,
                    Error = validation.Error
                };
            }
            provider.EnsureDirectories();
            return new Resolution
            {
                AppKind = appKind,
                Provider = provider,
                Bootstrap = new BootstrapConfig
                {
                    LayoutMode = DataLayoutMode.Portable,
                    DataRoot = data,
                    LastKnownValidRoot = data,
                    FirstRunPromptCompleted = true
                },
                Mode = DataLayoutMode.Portable,
                DataRoot = data,
                WebView2UserDataFolder = provider.WebView2Dir,
                PortableFlagPath = portableFlag
            };
        }

        BootstrapConfig bootstrap;
        try
        {
            bootstrap = BootstrapStore.LoadOrCreate(appKind);
        }
        catch (InvalidDataException ex)
        {
            return new Resolution
            {
                AppKind = appKind,
                Provider = new ArtVaultLegacyLocalProvider(),
                Bootstrap = new BootstrapConfig(),
                Mode = DataLayoutMode.Unset,
                Error = "Повреждён bootstrap.json: " + ex.Message
            };
        }

        if (!string.IsNullOrWhiteSpace(bootstrap.RelocationJournalPath) &&
            File.Exists(bootstrap.RelocationJournalPath) &&
            string.Equals(bootstrap.MigrationState, "relocating", StringComparison.OrdinalIgnoreCase))
        {
            return new Resolution
            {
                AppKind = appKind,
                Provider = ResolveConfirmedProvider(bootstrap),
                Bootstrap = bootstrap,
                Mode = bootstrap.LayoutMode == DataLayoutMode.Unset
                    ? DataLayoutMode.LegacyLocalAppData
                    : bootstrap.LayoutMode,
                DataRoot = bootstrap.LastKnownValidRoot ?? bootstrap.DataRoot,
                NeedsRelocationResume = true
            };
        }

        if (bootstrap.LayoutMode is (DataLayoutMode.CollectionData or DataLayoutMode.Portable) &&
            !string.IsNullOrWhiteSpace(bootstrap.DataRoot))
        {
            if (!Directory.Exists(bootstrap.DataRoot))
            {
                return new Resolution
                {
                    AppKind = appKind,
                    Provider = new ArtVaultCollectionDataRootProvider(bootstrap.DataRoot),
                    Bootstrap = bootstrap,
                    Mode = bootstrap.LayoutMode,
                    DataRoot = bootstrap.DataRoot,
                    UnavailableDataRoot = bootstrap.DataRoot,
                    Error = "Выбранный диск/каталог данных недоступен."
                };
            }

            var provider = new ArtVaultCollectionDataRootProvider(bootstrap.DataRoot);
            return new Resolution
            {
                AppKind = appKind,
                Provider = provider,
                Bootstrap = bootstrap,
                Mode = bootstrap.LayoutMode,
                DataRoot = bootstrap.DataRoot,
                WebView2UserDataFolder = ResolveWebView2Folder(provider, appKind)
            };
        }

        var legacyHas = ArtVaultLegacyLocalProvider.HasExistingProfiles();
        var needsPrompt = !bootstrap.FirstRunPromptCompleted && legacyHas;

        return new Resolution
        {
            AppKind = appKind,
            Provider = new ArtVaultLegacyLocalProvider(),
            Bootstrap = bootstrap,
            Mode = DataLayoutMode.LegacyLocalAppData,
            NeedsFirstRunPrompt = needsPrompt,
            WebView2UserDataFolder = ResolveWebView2Folder(new ArtVaultLegacyLocalProvider(), appKind)
        };
    }

    public static Resolution Resolve(string? exeDirectory = null, bool allowDebugStageFallback = false) =>
        Resolve(AppKind.ArtVault, exeDirectory, allowDebugStageFallback);

    private static bool LooksLikeLegacyFlatStageRoot(string root)
    {
        if (Directory.Exists(Path.Combine(root, "Profiles")))
            return false;

        return Directory.Exists(Path.Combine(root, "Classic"))
               || Directory.Exists(Path.Combine(root, "16"))
               || Directory.Exists(Path.Combine(root, "18"));
    }

    private static IAppDataRootProvider ResolveConfirmedProvider(BootstrapConfig bootstrap)
    {
        var root = bootstrap.LastKnownValidRoot;
        if (!string.IsNullOrWhiteSpace(root) && Directory.Exists(root) &&
            bootstrap.LayoutMode is DataLayoutMode.CollectionData or DataLayoutMode.Portable)
            return new ArtVaultCollectionDataRootProvider(root);
        return new ArtVaultLegacyLocalProvider();
    }

    public static string ResolveWebView2Folder(IAppDataRootProvider provider, AppKind kind)
    {
        var isolated = ArtVaultIsolationRoots.TryGetWebView2Root();
        if (!string.IsNullOrWhiteSpace(isolated))
        {
            Directory.CreateDirectory(isolated);
            return isolated;
        }

        if (provider is ArtVaultCollectionDataRootProvider av)
            return av.WebView2Dir;
#pragma warning disable CS0618
        if (provider is SuiteDataRootProvider suite)
            return suite.GetWebView2UserDataFolder(kind);
#pragma warning restore CS0618
        return Path.Combine(provider.GetAppRoot(kind), "WebView2");
    }
}
