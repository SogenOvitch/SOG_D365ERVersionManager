namespace D365ERVersionManager.Core.Clients;

/// <summary>Where the <see cref="ClientCatalog"/> is kept.</summary>
public interface IClientCatalogStore
{
    ClientCatalog Catalog { get; }

    /// <summary>What went wrong when the file was read; null when it was read, or is not there yet.</summary>
    string? LoadError { get; }

    /// <summary>Writes the catalog.</summary>
    /// <returns>What went wrong, or null.</returns>
    string? Save();
}
