namespace TommyFries;

static class Program
{
    [STAThread]
    static void Main(string[] args)
    {
        ApplicationConfiguration.Initialize();
        ToolStripManager.Renderer = new DarkRenderer();

        string dataDir = DataLocation.Resolve();
        string? selftest = null, outFile = null;

        // TommyFries.exe --after <pid> [...]   started by a restart: wait until the old copy and its engine are gone
        if (args.Length >= 2 && args[0] == "--after" && int.TryParse(args[1], out int oldPid))
        {
            args = args[2..];
            WaitForOldCopy(oldPid, args.Length >= 3 && args[0] == "--selftest" ? args[2] : args.Length >= 2 && args[0] == "--data" ? Path.GetFullPath(args[1]) : dataDir);
        }

        // TommyFries.exe --mcp [dataDir]   the connector an AI app starts: relays MCP between stdio and the open window
        if (args.Length >= 1 && args[0] == "--mcp")
        {
            Environment.Exit(McpConnector.Run(args.Length >= 2 ? Path.GetFullPath(args[1]) : dataDir));
            return;
        }

        // TommyFries.exe --data <dir>   run normally on a given data folder (used when the connector opens the window)
        if (args.Length >= 2 && args[0] == "--data")
        {
            dataDir = Path.GetFullPath(args[1]);
            args = args[2..];
        }

        // TommyFries.exe --where <file>   writes the data folder it would use, then exits
        if (args.Length >= 2 && args[0] == "--where")
        {
            File.WriteAllText(args[1], dataDir);
            return;
        }

        // TommyFries.exe --selftest write|read <dataDir> <resultFile>
        if (args.Length >= 4 && args[0] == "--selftest")
        {
            selftest = args[1];
            dataDir = args[2];
            outFile = args[3];
        }

        Application.Run(new MainForm(dataDir, selftest, outFile));
    }

    /// <summary>
    /// The engine only takes switches such as the proxy when it starts, and it refuses to start twice on one
    /// data folder, so a restart waits for the old process and for the engine's lock file to be released.
    /// </summary>
    static void WaitForOldCopy(int pid, string dataDir)
    {
        try { using var old = System.Diagnostics.Process.GetProcessById(pid); old.WaitForExit(20000); } catch { }
        string lockFile = Path.Combine(dataDir, "web", "EBWebView", "lockfile");
        var until = DateTime.Now.AddSeconds(15);
        while (DateTime.Now < until)
        {
            if (!File.Exists(lockFile)) return;
            try { using var f = new FileStream(lockFile, FileMode.Open, FileAccess.ReadWrite, FileShare.None); return; }
            catch (IOException) { Thread.Sleep(200); }
            catch { return; }
        }
    }
}

static class DataLocation
{
    /// <summary>
    /// Where accounts and logins live:
    ///  1. next to the exe, if a data folder with accounts is already there (existing installs keep working);
    ///  2. next to the exe, if a file named "portable.txt" sits beside it (USB-stick mode);
    ///  3. otherwise the user's own %LOCALAPPDATA%\TommyFries, which works wherever the exe is installed.
    /// </summary>
    public static string Resolve()
    {
        string exeDir = AppContext.BaseDirectory;
        string local = Path.Combine(exeDir, "data");
        if (File.Exists(Path.Combine(local, "accounts.json"))) return local;
        if (File.Exists(Path.Combine(exeDir, "portable.txt"))) return local;
        return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "TommyFries");
    }

    public static bool IsPortable(string dataDir) =>
        string.Equals(Path.GetFullPath(dataDir).TrimEnd('\\'), Path.GetFullPath(Path.Combine(AppContext.BaseDirectory, "data")).TrimEnd('\\'),
            StringComparison.OrdinalIgnoreCase);
}
