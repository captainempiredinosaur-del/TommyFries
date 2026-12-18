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
