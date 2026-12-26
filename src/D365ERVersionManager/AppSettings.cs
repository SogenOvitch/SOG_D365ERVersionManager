using System.IO;
using WpfKit.Windows;

namespace D365ERVersionManager;

/// <summary>User settings of the window, in <c>settings.json</c>. A new setting is a new property with its default.</summary>
public sealed class AppSettings
{
    /// <summary>null until the window was closed once.</summary>
    public WindowPlacement? Window { get; set; }

    /// <summary>Width of the list of clients, in DIPs.</summary>
    public double ListWidth { get; set; } = 320;
}

/// <summary>Where the tool keeps its files: <c>%APPDATA%\D365ERVersionManager</c>.</summary>
public static class AppFiles
{
    /// <summary>Names another folder, to leave the real one alone.</summary>
    public const string OverrideVariable = "D365ERVERSIONMANAGER_DATA";

    public static string Folder { get; } =
        Environment.GetEnvironmentVariable(OverrideVariable) is { Length: > 0 } custom
            ? Path.GetFullPath(custom)
            : Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ApplicationData), "D365ERVersionManager");

    public static string Settings => Path.Combine(Folder, "settings.json");

    public static string Clients => Path.Combine(Folder, "clients.json");

    /// <summary>The lists of configurations and the XML downloaded, a folder per environment.</summary>
    public static string Environments => Path.Combine(Folder, "environments");

    /// <summary>The tokens, encrypted for the Windows user.</summary>
    public static string SignIns => Path.Combine(Folder, "signins.cache");
}
