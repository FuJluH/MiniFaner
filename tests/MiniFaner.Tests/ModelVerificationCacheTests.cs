using MiniFaner.Core.Hosting;

namespace MiniFaner.Tests;

public sealed class ModelVerificationCacheTests
{
    [Fact]
    public void MissingFileVerifiesNothing()
    {
        string path = TempPath(out string directory);
        try
        {
            ModelVerificationCache cache = ModelVerificationCache.Load(path);
            Assert.False(cache.IsVerified("am02", 0x5570, "2.2.0"));
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void RememberedModelSurvivesReload()
    {
        string path = TempPath(out string directory);
        try
        {
            ModelVerificationCache cache = ModelVerificationCache.Load(path);
            cache.Remember("am02", 0x5570, "2.2.0");
            Assert.True(cache.IsVerified("am02", 0x5570, "2.2.0"));

            ModelVerificationCache reloaded = ModelVerificationCache.Load(path);
            Assert.True(reloaded.IsVerified("am02", 0x5570, "2.2.0"));
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void CacheRequiresTheSameModelChipAndEcVersion()
    {
        string path = TempPath(out string directory);
        try
        {
            ModelVerificationCache cache = ModelVerificationCache.Load(path);
            cache.Remember("am02", 0x5570, "2.2.0");
            Assert.False(cache.IsVerified("m5plus", 0x5570, "2.2.0"));
            Assert.False(cache.IsVerified("am02", 0x5571, "2.2.0"));
            Assert.False(cache.IsVerified("am02", 0x5570, "2.2.1"));
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void RememberReplacesTheEntryOfTheSameModel()
    {
        string path = TempPath(out string directory);
        try
        {
            ModelVerificationCache cache = ModelVerificationCache.Load(path);
            cache.Remember("am02", 0x5570, "2.2.0");
            cache.Remember("am02", 0x5570, "2.2.1");
            Assert.False(cache.IsVerified("am02", 0x5570, "2.2.0"));
            Assert.True(cache.IsVerified("am02", 0x5570, "2.2.1"));
        }
        finally
        {
            Cleanup(directory);
        }
    }

    [Fact]
    public void ClearDropsEveryEntry()
    {
        string path = TempPath(out string directory);
        try
        {
            ModelVerificationCache cache = ModelVerificationCache.Load(path);
            cache.Remember("am02", 0x5570, "2.2.0");
            Assert.True(ModelVerificationCache.Clear(path));
            Assert.False(ModelVerificationCache.Load(path).IsVerified("am02", 0x5570, "2.2.0"));
        }
        finally
        {
            Cleanup(directory);
        }
    }

    static string TempPath(out string directory)
    {
        directory = Path.Combine(Path.GetTempPath(), "minifaner-tests", Guid.NewGuid().ToString("N"));
        return Path.Combine(directory, "model-verify.json");
    }

    static void Cleanup(string directory)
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
