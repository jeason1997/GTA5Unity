using System;
using System.IO;
using System.Threading;
using CodeWalker.GameFiles;
using CodeWalker.World;

/// <summary>Owns the CodeWalker archive cache and spatial index for one map viewer.</summary>
public sealed class GtaWorldSource : IDisposable
{
    // RpfManager, the hash index, and GTA5Keys hold process-wide state in CodeWalker.
    private static readonly SemaphoreSlim sourceLease = new SemaphoreSlim(1, 1);
    private readonly string root;
    private readonly string startupCache;
    private bool hasLease;

    public GameFileCache Cache { get; }
    public Space Space { get; } = new Space();

    public GtaWorldSource(string root, string startupCache)
    {
        if (string.IsNullOrWhiteSpace(root))
            throw new ArgumentException("未配置 GTA V Enhanced 游戏目录。", nameof(root));

        // Virtual RPF paths on Windows are relative to this directory, without a trailing slash.
        this.root = Path.GetFullPath(root).TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        this.startupCache = startupCache;
        Cache = new GameFileCache(2L * 1024 * 1024 * 1024, 10, this.root, true, "", false,
            "Installers;_CommonRedist");
    }

    // Call Initialize and Pump on a worker. Join the worker before disposing the source.
    public void Initialize(Action<string> status, Action<string> error, CancellationToken token)
    {
        if (hasLease)
            throw new InvalidOperationException("This world source has already been initialized.");

        if (!File.Exists(Path.Combine(root, "GTA5_Enhanced.exe")) ||
            !File.Exists(Path.Combine(root, "common.rpf")))
            throw new DirectoryNotFoundException("GTA V Enhanced 游戏文件不完整，或路径有误：" + root);

        sourceLease.Wait(token);
        hasLease = true;
        bool initializing = true;
        void Report(string message)
        {
            if (initializing)
                token.ThrowIfCancellationRequested();
            status?.Invoke(message);
        }
        void ReportError(string message)
        {
            if (initializing)
                token.ThrowIfCancellationRequested();
            error?.Invoke(message);
        }

        try
        {
            Report("Opening GTA V Enhanced archives...");
            ArchiveStartupCache.Load(root, startupCache);
            Cache.Init(Report, ReportError);
            if (Cache.YmapDict == null || Cache.YmapDict.Count == 0 ||
                Cache.YtypDict == null || Cache.YtypDict.Count == 0)
                throw new InvalidDataException("CodeWalker 未读取到有效的 YMAP 或 YTYP：" + root);
            Space.Init(Cache, Report);
            token.ThrowIfCancellationRequested();
        }
        catch
        {
            Dispose();
            throw;
        }
        finally
        {
            initializing = false;
        }
    }

    public bool Pump(CancellationToken token)
    {
        token.ThrowIfCancellationRequested();
        return Cache.ContentThreadProc();
    }

    public void Dispose()
    {
        if (!hasLease) return;
        hasLease = false;
        try { Cache.Clear(); }
        finally { sourceLease.Release(); }
    }
}
