using System.IO;
using D365ERVersionManager.Core.Clients;
using WpfKit.Settings;

namespace D365ERVersionManager;

/// <summary>Keeps the clients in <c>clients.json</c>, through the settings store of WpfKit.</summary>
public sealed class ClientCatalogStore : IClientCatalogStore
{
    private readonly JsonSettingsStore<ClientCatalog> _file;

    public ClientCatalogStore(string path)
    {
        _file = new JsonSettingsStore<ClientCatalog>(path);
        if (_file.LoadError is null) return;

        // The first save would replace the list that could not be read: keep a copy to repair
        string copy = $"{path}.{DateTime.Now:yyyyMMdd-HHmmss}.unreadable";
        try
        {
            File.Copy(path, copy);
            LoadError = $"The list of clients could not be read, it was copied to {copy}. {_file.LoadError}";
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            LoadError = $"The list of clients could not be read, nor copied ({exception.Message}): adding a client replaces it. {_file.LoadError}";
        }
    }

    public ClientCatalog Catalog => _file.Settings;

    public string? LoadError { get; }

    public string? Save() => _file.Save() ? null : _file.SaveError;
}
