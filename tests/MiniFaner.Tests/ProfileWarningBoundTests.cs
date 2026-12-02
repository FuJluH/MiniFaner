using MiniFaner.Core.Config;

namespace MiniFaner.Tests;

public sealed class ProfileWarningBoundTests
{
    [Fact]
    public void RepeatedUnresolvedProfileNamesKeepWarningsBounded()
    {
        string directory = Path.Combine(Path.GetTempPath(), "minifaner-tests", Guid.NewGuid().ToString("N"));
        try
        {
            ProfileStore store = new(directory);
            store.Load(180);
            Assert.NotEmpty(store.Warnings);
            for (int index = 0; index < 500; index++)
            {
                store.GetOrEnsure("missing-" + index, 180);
            }

            Assert.Equal(ProfileStore.MaxWarnings, store.Warnings.Count);
            Assert.Contains(store.Warnings, warning => warning.Contains("missing-0", StringComparison.Ordinal));
        }
        finally
        {
            try
            {
                if (Directory.Exists(directory))
                {
                    Directory.Delete(directory, true);
                }
            }
            catch
            {
            }
        }
    }
}
