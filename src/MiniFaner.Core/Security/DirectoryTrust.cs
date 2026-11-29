using System.Security.AccessControl;
using System.Security.Principal;

namespace MiniFaner.Core.Security;

public sealed class TrustRule
{
    public TrustRule(SecurityIdentifier sid, FileSystemRights rights, AccessControlType access, bool inheritOnly)
    {
        Sid = sid;
        Rights = rights;
        Access = access;
        InheritOnly = inheritOnly;
    }

    public SecurityIdentifier Sid { get; }

    public FileSystemRights Rights { get; }

    public AccessControlType Access { get; }

    public bool InheritOnly { get; }
}

public static class DirectoryTrust
{
    public const string FailureEmpty = "empty";
    public const string FailureOwner = "owner";
    public const string FailureWrite = "write";
    public const string FailureReparse = "reparse";
    public const string FailureError = "error";

    public static readonly FileSystemRights WriteRights = FileSystemRights.WriteData | FileSystemRights.AppendData | FileSystemRights.Delete | FileSystemRights.DeleteSubdirectoriesAndFiles | FileSystemRights.ChangePermissions | FileSystemRights.TakeOwnership;

    static readonly SecurityIdentifier TrustedInstallerSid = new("S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464");

    public static bool Check(string? directory, out string code, out string detail)
    {
        code = FailureEmpty;
        detail = string.Empty;
        if (string.IsNullOrWhiteSpace(directory))
        {
            return false;
        }

        string full;
        try
        {
            full = Path.GetFullPath(directory);
        }
        catch (Exception ex)
        {
            code = FailureError;
            detail = ex.Message;
            return false;
        }

        string root = Path.GetPathRoot(full) ?? string.Empty;
        if (full.Length > root.Length)
        {
            full = full.TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
        }

        if (full.Length == 0)
        {
            code = FailureEmpty;
            return false;
        }

        DirectoryInfo? current = new(full);
        bool leaf = true;
        while (current != null)
        {
            if (!CheckEntry(current, leaf, out code, out detail))
            {
                return false;
            }

            leaf = false;
            current = current.Parent;
        }

        code = string.Empty;
        detail = string.Empty;
        return true;
    }

    public static bool CheckAcl(SecurityIdentifier owner, IReadOnlyList<TrustRule> rules, bool includeAppend, out string code, out string detail)
    {
        if (!IsPrivileged(owner))
        {
            code = FailureOwner;
            detail = owner.Value;
            return false;
        }

        FileSystemRights forbidden = includeAppend ? WriteRights : WriteRights & ~FileSystemRights.AppendData;
        foreach (TrustRule rule in rules)
        {
            if (rule.Access != AccessControlType.Allow || rule.InheritOnly)
            {
                continue;
            }

            if ((rule.Rights & forbidden) == 0 || IsPrivileged(rule.Sid))
            {
                continue;
            }

            code = FailureWrite;
            detail = rule.Sid.Value;
            return false;
        }

        code = string.Empty;
        detail = string.Empty;
        return true;
    }

    public static bool IsPrivileged(SecurityIdentifier sid)
    {
        return sid.IsWellKnown(WellKnownSidType.LocalSystemSid)
            || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
            || sid.Equals(TrustedInstallerSid)
            || sid.Value.StartsWith("S-1-5-80-", StringComparison.Ordinal);
    }

    static bool CheckEntry(DirectoryInfo directory, bool leaf, out string code, out string detail)
    {
        try
        {
            if (leaf && (directory.Attributes & FileAttributes.ReparsePoint) != 0)
            {
                code = FailureReparse;
                detail = directory.FullName;
                return false;
            }

            DirectorySecurity security = directory.GetAccessControl(AccessControlSections.Owner | AccessControlSections.Access);
            IdentityReference? ownerReference = security.GetOwner(typeof(SecurityIdentifier));
            if (ownerReference is not SecurityIdentifier owner || !IsPrivileged(owner))
            {
                code = FailureOwner;
                detail = ownerReference?.Value ?? string.Empty;
                return false;
            }

            List<TrustRule> rules = new();
            foreach (FileSystemAccessRule rule in security.GetAccessRules(true, true, typeof(SecurityIdentifier)))
            {
                if (rule.IdentityReference is SecurityIdentifier sid)
                {
                    rules.Add(new TrustRule(sid, rule.FileSystemRights, rule.AccessControlType, (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0));
                }
            }

            return CheckAcl(owner, rules, leaf, out code, out detail);
        }
        catch (Exception ex)
        {
            code = FailureError;
            detail = directory.FullName + ": " + ex.Message;
            return false;
        }
    }
}
