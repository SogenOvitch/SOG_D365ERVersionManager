using System.Text.Json;
using D365ERVersionManager.Core.Clients;
using D365ERVersionManager.Core.Service;
using D365KnowledgeBase.ERCore;

namespace D365ERVersionManager.Core.Configurations;

/// <summary>The versions of an environment, as last listed.</summary>
/// <param name="SyncedAt">UTC.</param>
/// <param name="Filters">What the list was limited to.</param>
/// <param name="Versions">The versions.</param>
public sealed record VersionList(DateTime SyncedAt, IReadOnlyList<ErVersionFilter> Filters, IReadOnlyList<ErConfigurationVersion> Versions);

public enum DownloadState
{
    None,

    /// <summary>The file holds the version as last listed.</summary>
    Current,

    /// <summary>The version changed in the environment since, or the file did.</summary>
    Outdated,
}

/// <summary>
/// What the tool keeps of an environment: its last list and the XML downloaded, in a folder named after its host. An
/// environment renamed in the list keeps its files.
/// </summary>
/// <param name="root">The folder of all the environments.</param>
/// <param name="url">The address of the environment.</param>
public sealed class EnvironmentFiles(string root, string url)
{
    private static readonly HashSet<char> Forbidden = [.. Path.GetInvalidFileNameChars()];

    private readonly string _folder = Path.Combine(root, SafeName(new Uri(url).Authority));

    public string XmlFolder => Path.Combine(_folder, "xml");

    private string ListPath => Path.Combine(_folder, "versions.json");

    /// <summary>What was imported into the environment, one line each.</summary>
    public string ImportLogPath => Path.Combine(_folder, "imports.log");

    /// <summary>null when nothing was listed yet, or when the file cannot be read: listing again replaces it.</summary>
    public VersionList? LoadList()
    {
        try
        {
            return JsonSerializer.Deserialize<VersionList>(File.ReadAllText(ListPath), ServiceJson.Options) is { Versions: not null, Filters: not null } list ? list : null;
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException or JsonException)
        {
            return null;
        }
    }

    public void SaveList(VersionList list) => Write(ListPath, JsonSerializer.SerializeToUtf8Bytes(list, ServiceJson.Options));

    /// <summary>Name and number for the reader; the id because two configurations can have the same name.</summary>
    public string XmlPath(ErConfigurationVersion version)
    {
        string name = SafeName(version.Name);
        if (name.Length > 100) name = name[..100].TrimEnd();
        return Path.Combine(XmlFolder, $"{name}.{SafeName(version.PublicVersionNumber)} ({version.ConfigurationGuid.ToString("N")[..8]}).xml");
    }

    /// <summary>The file takes the date of the version: another date later tells that one of them changed.</summary>
    public void SaveXml(ErConfigurationVersion version, byte[] xml)
    {
        string path = XmlPath(version);
        Write(path, xml);
        File.SetLastWriteTimeUtc(path, DateOf(version));
    }

    public DownloadState StateOf(ErConfigurationVersion version)
    {
        var file = new FileInfo(XmlPath(version));
        if (!file.Exists) return DownloadState.None;
        return (file.LastWriteTimeUtc - DateOf(version)).Duration() < TimeSpan.FromSeconds(2) ? DownloadState.Current : DownloadState.Outdated;
    }

    public void LogImport(string line)
    {
        Directory.CreateDirectory(_folder);
        File.AppendAllText(ImportLogPath, line + Environment.NewLine);
    }

    /// <summary>D365 writes an empty date as 1900-01-01; Windows has none before 1601.</summary>
    private static DateTime DateOf(ErConfigurationVersion version) =>
        version.ModifiedDateTime.Year < 1900 ? new DateTime(1900, 1, 1, 0, 0, 0, DateTimeKind.Utc) : version.ModifiedDateTime;

    /// <summary>Written aside then swapped in: a failure leaves the previous file.</summary>
    private static void Write(string path, byte[] content)
    {
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        string temporary = path + ".tmp";
        File.WriteAllBytes(temporary, content);
        File.Move(temporary, path, overwrite: true);
    }

    private static string SafeName(string name) => string.Concat(name.Select(c => Forbidden.Contains(c) ? '_' : c)).Trim();
}
