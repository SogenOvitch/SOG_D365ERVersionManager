using D365ERVersionManager.Core.Service;

namespace D365ERVersionManager.Tests;

public class ErVersionFilterTests
{
    [Theory]
    [InlineData("Name", " GST* ", "GST*")]
    [InlineData("Status", "!draft", "!Draft")]
    [InlineData("Status", "completed, Shared", "Completed,Shared")]
    [InlineData("VersionNumber", "10..20", "10..20")]
    [InlineData("VersionDateTime", "2026-01-31", "2026-01-31T00:00:00..2026-01-31T23:59:59")]
    [InlineData("VersionDateTime", "2026-01-01..2026-01-31", "2026-01-01T00:00:00..2026-01-31T23:59:59")]
    [InlineData("ModifiedDateTime", "2026-01-31..", "2026-01-31T00:00:00..")]
    [InlineData("ModifiedDateTime", "..2026-01-31T08:30:00Z", "..2026-01-31T08:30:00")]
    [InlineData("ModifiedDateTime", "2026-01-31T08:30:00", "2026-01-31T08:30:00")]
    [InlineData("ConfigurationGuid", "00000001-0000-0000-0000-000000000000", "{00000001-0000-0000-0000-000000000000}")]
    public void ARangeIsSentAsTheServiceReadsIt(string field, string typed, string sent) =>
        Assert.Equal(sent, new ErVersionFilter(field, typed).ToService().Range);

    [Theory]
    [InlineData("Status", "Finished")]
    [InlineData("VersionNumber", "ten")]
    [InlineData("VersionDateTime", "31/01/2026")]
    [InlineData("VersionDateTime", "2026-02-30")]
    [InlineData("VersionDateTime", "..")]
    [InlineData("ConfigurationGuid", "GST*")]
    public void ARangeTheServiceCannotReadIsRefused(string field, string typed)
    {
        var exception = Assert.Throws<FormatException>(() => new ErVersionFilter(field, typed).ToService());
        Assert.Contains(typed, exception.Message);
    }
}
