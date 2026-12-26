namespace D365ERVersionManager.Core.Service;

/// <summary>What <c>getInfo</c> of SOG_ER answers.</summary>
public sealed record ErEnvironmentInfo(int ServiceVersion, string ApplicationBuild, string UserId, bool CanExport, bool CanImport);
