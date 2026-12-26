namespace D365ERVersionManager.Core.Service;

/// <summary>A version of a configuration, as <c>getVersions</c> of SOG_ER lists it. Dates are UTC.</summary>
public sealed record ErConfigurationVersion
{
    public Guid ConfigurationGuid { get; init; }
    public string Name { get; init; } = string.Empty;
    public string Description { get; init; } = string.Empty;
    public string Vendor { get; init; } = string.Empty;

    /// <summary>The internal number: what identifies the version in its configuration.</summary>
    public int VersionNumber { get; init; }

    /// <summary>The number D365 shows: 82.155.301.</summary>
    public string PublicVersionNumber { get; init; } = string.Empty;

    /// <summary>Draft, Completed, Shared or Discontinued.</summary>
    public string Status { get; init; } = string.Empty;

    public string VersionDescription { get; init; } = string.Empty;
    public DateTime VersionDateTime { get; init; }
    public DateTime ModifiedDateTime { get; init; }
    public string ModifiedBy { get; init; } = string.Empty;
    public string CountryRegionCodes { get; init; } = string.Empty;

    /// <summary>The configuration this version is based on; empty for a root model.</summary>
    public Guid ParentGuid { get; init; }
    public string ParentName { get; init; } = string.Empty;
    public int ParentVersionNumber { get; init; }

    public bool HasModel { get; init; }
    public bool HasModelMapping { get; init; }
    public bool HasFormat { get; init; }

    /// <summary>D365 exports the completed and shared versions only.</summary>
    public bool CanExport { get; init; }
}
