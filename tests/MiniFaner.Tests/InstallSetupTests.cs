using System.Security.AccessControl;
using System.Security.Principal;
using MiniFaner.Core.Security;
using MiniFaner.Core.Setup;

namespace MiniFaner.Tests;

public sealed class InstallSetupTests
{
    static readonly SecurityIdentifier SystemSid = new(WellKnownSidType.LocalSystemSid, null);
    static readonly SecurityIdentifier UsersSid = new(WellKnownSidType.BuiltinUsersSid, null);
    static readonly SecurityIdentifier AdministratorsSid = new(WellKnownSidType.BuiltinAdministratorsSid, null);

    static string ProgramFiles => Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles);

    [Fact]
    public void DefaultTargetIsUnderProgramFiles()
    {
        Assert.True(InstallTarget.TryNormalize(InstallTarget.Default, out string path, out string code, out _));
        Assert.Equal(string.Empty, code);
        Assert.StartsWith(Path.GetFullPath(ProgramFiles), path, StringComparison.OrdinalIgnoreCase);
        Assert.EndsWith(InstallTarget.ProductFolderName, path, StringComparison.Ordinal);
    }

    [Fact]
    public void RelativeTargetIsRejected()
    {
        Assert.False(InstallTarget.TryNormalize(@"MiniFaner\bin", out _, out string code, out _));
        Assert.Equal(InstallTarget.FailureNotRooted, code);
    }

    [Fact]
    public void NetworkTargetIsRejected()
    {
        Assert.False(InstallTarget.TryNormalize(@"\\server\share\MiniFaner", out _, out string code, out _));
        Assert.Equal(InstallTarget.FailureNetwork, code);
    }

    [Fact]
    public void DriveRootIsRejected()
    {
        Assert.False(InstallTarget.TryNormalize(Path.GetPathRoot(ProgramFiles) ?? @"C:\", out _, out string code, out _));
        Assert.Equal(InstallTarget.FailureDriveRoot, code);
    }

    [Fact]
    public void UserProfileIsRejected()
    {
        string downloads = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), "Downloads", "MiniFaner");
        Assert.False(InstallTarget.TryNormalize(downloads, out _, out string code, out _));
        Assert.Equal(InstallTarget.FailureForbidden, code);
    }

    [Fact]
    public void QuotedTargetIsRejected()
    {
        Assert.False(InstallTarget.TryNormalize("\"" + InstallTarget.Default + "\"", out _, out string code, out _));
        Assert.Equal(InstallTarget.FailureInvalid, code);
    }

    [Fact]
    public void TrailingSeparatorIsTrimmed()
    {
        string candidate = InstallTarget.Default + Path.DirectorySeparatorChar;
        Assert.True(InstallTarget.TryNormalize(candidate, out string path, out _, out _));
        Assert.False(path.EndsWith(Path.DirectorySeparatorChar));
    }

    [Fact]
    public void InstallArgumentsParseTargetAndConsent()
    {
        string[] args = { "--install", "--target", InstallTarget.Default, "--accept-pawnio" };
        Assert.True(InstallArguments.TryParse(args, out InstallOptions? options, out _, out _));
        Assert.NotNull(options);
        Assert.True(options!.AcceptPawnIo);
        Assert.True(InstallTarget.TryNormalize(InstallTarget.Default, out string expected, out _, out _));
        Assert.Equal(expected, options.Target);
    }

    [Fact]
    public void InstallArgumentsParseInlineTarget()
    {
        string[] args = { "--install", "--target=" + InstallTarget.Default };
        Assert.True(InstallArguments.TryParse(args, out InstallOptions? options, out _, out _));
        Assert.NotNull(options);
        Assert.False(options!.AcceptPawnIo);
    }

    [Fact]
    public void InstallArgumentsDefaultTarget()
    {
        string[] args = { "install" };
        Assert.True(InstallArguments.TryParse(args, out InstallOptions? options, out _, out _));
        Assert.NotNull(options);
        Assert.Equal(InstallTarget.Default, options!.Target, ignoreCase: true);
    }

    [Fact]
    public void InstallArgumentsMissingTargetValue()
    {
        string[] args = { "--install", "--target" };
        Assert.False(InstallArguments.TryParse(args, out _, out string code, out _));
        Assert.Equal(InstallArguments.ErrorMissingTarget, code);
    }

    [Fact]
    public void InstallArgumentsRejectUnknown()
    {
        string[] args = { "--install", "--bogus" };
        Assert.False(InstallArguments.TryParse(args, out _, out string code, out string detail));
        Assert.Equal(InstallArguments.ErrorUnknown, code);
        Assert.Equal("--bogus", detail);
    }

    [Fact]
    public void InstallArgumentsRejectUntrustedTarget()
    {
        string[] args = { "--install", "--target", Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData), "MiniFaner", "bin") };
        Assert.False(InstallArguments.TryParse(args, out _, out string code, out _));
        Assert.StartsWith(InstallArguments.ErrorTargetPrefix, code, StringComparison.Ordinal);
    }

    [Fact]
    public void QuoteSpacesAndTrailingBackslash()
    {
        Assert.Equal("\"C:\\Program Files\\MiniFaner\"", InstallArguments.Quote(@"C:\Program Files\MiniFaner"));
        Assert.Equal(@"C:\Plain\Dir", InstallArguments.Quote(@"C:\Plain\Dir"));
        Assert.Equal("\"" + @"C:\Dir \\" + "\"", InstallArguments.Quote("C:\\Dir \\"));
    }

    [Fact]
    public void ServiceImagePathParsesQuotedAndPlain()
    {
        Assert.Equal(@"C:\Program Files\MiniFaner\MiniFanerSvc.exe", ServiceImagePath.Parse("\"C:\\Program Files\\MiniFaner\\MiniFanerSvc.exe\" --service"));
        Assert.Equal(@"C:\MiniFaner\MiniFanerSvc.exe", ServiceImagePath.Parse(@"C:\MiniFaner\MiniFanerSvc.exe --install"));
        Assert.Null(ServiceImagePath.Parse(null));
        Assert.Null(ServiceImagePath.Parse("   "));
    }

    [Fact]
    public void AclAcceptsSystemOwnedDirectory()
    {
        List<TrustRule> rules = new()
        {
            new TrustRule(AdministratorsSid, FileSystemRights.Modify, AccessControlType.Allow, false),
            new TrustRule(UsersSid, FileSystemRights.ReadAndExecute, AccessControlType.Allow, false),
        };
        Assert.True(DirectoryTrust.CheckAcl(SystemSid, rules, true, out string code, out _));
        Assert.Equal(string.Empty, code);
    }

    [Fact]
    public void AclRejectsUserWritableDirectory()
    {
        List<TrustRule> rules = new() { new TrustRule(UsersSid, FileSystemRights.Modify, AccessControlType.Allow, false) };
        Assert.False(DirectoryTrust.CheckAcl(SystemSid, rules, true, out string code, out string detail));
        Assert.Equal(DirectoryTrust.FailureWrite, code);
        Assert.Equal(UsersSid.Value, detail);
    }

    [Fact]
    public void AclIgnoresInheritOnlyRule()
    {
        List<TrustRule> rules = new() { new TrustRule(UsersSid, FileSystemRights.Modify, AccessControlType.Allow, true) };
        Assert.True(DirectoryTrust.CheckAcl(SystemSid, rules, true, out _, out _));
    }

    [Fact]
    public void AclIgnoresAppendOnAncestors()
    {
        List<TrustRule> rules = new() { new TrustRule(UsersSid, FileSystemRights.AppendData, AccessControlType.Allow, false) };
        Assert.True(DirectoryTrust.CheckAcl(SystemSid, rules, false, out _, out _));
        Assert.False(DirectoryTrust.CheckAcl(SystemSid, rules, true, out string code, out _));
        Assert.Equal(DirectoryTrust.FailureWrite, code);
    }

    [Fact]
    public void AclRejectsUntrustedOwner()
    {
        Assert.False(DirectoryTrust.CheckAcl(UsersSid, new List<TrustRule>(), true, out string code, out _));
        Assert.Equal(DirectoryTrust.FailureOwner, code);
    }

    [Fact]
    public void AclIgnoresDenyRules()
    {
        List<TrustRule> rules = new() { new TrustRule(UsersSid, FileSystemRights.FullControl, AccessControlType.Deny, false) };
        Assert.True(DirectoryTrust.CheckAcl(SystemSid, rules, true, out _, out _));
    }

    [Fact]
    public void PortableModeKeepsLocalDataRoot()
    {
        string local = Path.Combine(Path.GetTempPath(), "MiniFanerPortable");
        Assert.Equal(local, InstallTarget.EffectiveDataRoot(true, true, local));
        Assert.Equal(local, InstallTarget.EffectiveDataRoot(true, false, local));
    }

    [Fact]
    public void MissingServiceKeepsLocalDataRoot()
    {
        string local = Path.Combine(Path.GetTempPath(), "MiniFanerPortable");
        Assert.Equal(local, InstallTarget.EffectiveDataRoot(false, false, local));
    }

    [Fact]
    public void InstalledServiceUsesSharedDataRoot()
    {
        string local = Path.Combine(Path.GetTempPath(), "MiniFanerPortable");
        Assert.Equal(InstallTarget.SharedDataRoot, InstallTarget.EffectiveDataRoot(false, true, local));
        Assert.StartsWith(Path.GetFullPath(Environment.GetFolderPath(Environment.SpecialFolder.CommonApplicationData)), InstallTarget.SharedDataRoot, StringComparison.OrdinalIgnoreCase);
    }
}
