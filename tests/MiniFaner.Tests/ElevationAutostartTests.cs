using System.Globalization;
using System.Runtime.InteropServices;
using Microsoft.Win32.SafeHandles;
using MiniFaner.Core.Security;
using MiniFaner.Core.Setup;

namespace MiniFaner.Tests;

public sealed class ElevationAutostartTests
{
    const uint DaclSecurityInformation = 0x00000004;

    [Fact]
    public void DefaultLaunchRequiresElevation()
    {
        Assert.True(ElevationPlan.RequiresElevation(Array.Empty<string>()));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--minimized" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--portable" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--install-service" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--uninstall-service" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--start-service" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--stop-service" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--profile", "quiet" }));
        Assert.True(ElevationPlan.RequiresElevation(new[] { "--pawnio-consent" }));
    }

    [Fact]
    public void SelfCheckSkipsElevation()
    {
        Assert.False(ElevationPlan.RequiresElevation(new[] { "--selfcheck" }));
        Assert.False(ElevationPlan.RequiresElevation(new[] { "-s" }));
        Assert.False(ElevationPlan.RequiresElevation(new[] { "selfcheck" }));
        Assert.False(ElevationPlan.RequiresElevation(new[] { " --SELFCHECK " }));
        Assert.True(ElevationPlan.IsSelfCheck("-S"));
        Assert.False(ElevationPlan.IsSelfCheck("--start-service"));
    }

    [Fact]
    public void ForwardedArgumentsKeepQuoting()
    {
        Assert.Equal("--minimized --profile \"My Profile\"", ElevationPlan.QuoteArguments(new[] { "--minimized", "--profile", "My Profile" }));
        Assert.Equal("--portable", ElevationPlan.QuoteArguments(new[] { "--portable" }));
        Assert.Equal(string.Empty, ElevationPlan.QuoteArguments(Array.Empty<string>()));
    }

    [Fact]
    public void TaskXmlRunsAtLogonWithHighestRights()
    {
        string xml = AutostartTask.BuildXml("C:\\Program Files\\MiniFaner\\MiniFaner.exe", "S-1-5-21-1-2-3-1001", "desc & more");
        Assert.Contains("<RunLevel>HighestAvailable</RunLevel>", xml);
        Assert.Contains("<LogonType>InteractiveToken</LogonType>", xml);
        Assert.Contains("<UserId>S-1-5-21-1-2-3-1001</UserId>", xml);
        Assert.Contains("<Command>C:\\Program Files\\MiniFaner\\MiniFaner.exe</Command>", xml);
        Assert.Contains("<Arguments>--minimized</Arguments>", xml);
        Assert.Contains("<Description>desc &amp; more</Description>", xml);
        Assert.Contains("<URI>\\MiniFaner</URI>", xml);
        Assert.Contains("<LogonTrigger>", xml);
        Assert.Contains("<Enabled>true</Enabled>", xml);
    }

    [Fact]
    public void TaskArgumentsAreStable()
    {
        Assert.Equal("/Create /TN MiniFaner /XML C:\\Temp\\task.xml /F", string.Join(' ', AutostartTask.CreateArguments("C:\\Temp\\task.xml")));
        Assert.Equal("/Delete /TN MiniFaner /F", string.Join(' ', AutostartTask.DeleteArguments()));
        Assert.Equal("/Query /TN MiniFaner", string.Join(' ', AutostartTask.QueryArguments()));
        Assert.Equal("\"C:\\Apps\\X Y\\MiniFaner.exe\" --minimized", AutostartTask.CommandLine("C:\\Apps\\X Y\\MiniFaner.exe"));
        Assert.Equal("MiniFaner", AutostartTask.TaskName);
    }

    [Fact]
    public void SyncDescriptorsDeclareMandatoryLabel()
    {
        Assert.StartsWith("D:", UiSyncObjects.MutexDescriptor, StringComparison.Ordinal);
        Assert.StartsWith("D:", UiSyncObjects.EventDescriptor, StringComparison.Ordinal);
        Assert.StartsWith("S:", UiSyncObjects.SaclDescriptor, StringComparison.Ordinal);
        Assert.Contains("ML", UiSyncObjects.SaclDescriptor, StringComparison.Ordinal);
        Assert.Contains("NW", UiSyncObjects.SaclDescriptor, StringComparison.Ordinal);
        Assert.Contains("AU", UiSyncObjects.MutexDescriptor, StringComparison.Ordinal);
    }

    [Fact]
    public void SyncSecurityDescriptorsParse()
    {
        Assert.True(UiSyncObjects.TryValidateSecurity(out string error), error);
        Assert.Equal(string.Empty, error);
    }

    [Fact]
    public void MutexDescriptorIsAppliedToCreatedObject()
    {
        string mutexName = "Local\\MiniFaner.Acl." + Guid.NewGuid().ToString("N");
        using Mutex mutex = UiSyncObjects.CreateMutex(mutexName, out bool created);
        Assert.True(created);
        string sddl = ReadDaclSddl(mutex.SafeWaitHandle);
        Assert.StartsWith("D:", sddl, StringComparison.Ordinal);
        Assert.Contains("0x1f0001;;;AU)", sddl, StringComparison.OrdinalIgnoreCase);
    }

    static string ReadDaclSddl(SafeWaitHandle handle)
    {
        IntPtr descriptor = Marshal.AllocHGlobal(4096);
        try
        {
            if (!GetKernelObjectSecurity(handle, DaclSecurityInformation, descriptor, 4096, out _))
            {
                throw new InvalidOperationException("GetKernelObjectSecurity failed: " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture));
            }

            if (!ConvertSecurityDescriptorToStringSecurityDescriptorW(descriptor, 1, DaclSecurityInformation, out IntPtr text, out _))
            {
                throw new InvalidOperationException("ConvertSecurityDescriptorToStringSecurityDescriptor failed: " + Marshal.GetLastWin32Error().ToString(CultureInfo.InvariantCulture));
            }

            try
            {
                return Marshal.PtrToStringUni(text) ?? string.Empty;
            }
            finally
            {
                LocalFree(text);
            }
        }
        finally
        {
            Marshal.FreeHGlobal(descriptor);
        }
    }

    [DllImport("advapi32.dll", SetLastError = true)]
    static extern bool GetKernelObjectSecurity(SafeWaitHandle handle, uint securityInformation, IntPtr securityDescriptor, uint length, out uint needed);

    [DllImport("advapi32.dll", SetLastError = true, CharSet = CharSet.Unicode)]
    static extern bool ConvertSecurityDescriptorToStringSecurityDescriptorW(IntPtr securityDescriptor, uint revision, uint securityInformation, out IntPtr stringSecurityDescriptor, out uint stringLength);

    [DllImport("kernel32.dll")]
    static extern IntPtr LocalFree(IntPtr memory);

    [Fact]
    public void SyncObjectsAcceptStandardUserCallers()
    {
        string suffix = Guid.NewGuid().ToString("N");
        string mutexName = "Local\\MiniFaner.Test." + suffix;
        string eventName = "Local\\MiniFaner.TestEvent." + suffix;
        using Mutex mutex = UiSyncObjects.CreateMutex(mutexName, out bool mutexCreated);
        using EventWaitHandle show = UiSyncObjects.CreateShowEvent(eventName, out bool eventCreated);
        Assert.True(mutexCreated);
        Assert.True(eventCreated);
        using Mutex opened = Mutex.OpenExisting(mutexName);
        Assert.NotNull(opened);
        using EventWaitHandle openedEvent = EventWaitHandle.OpenExisting(eventName);
        openedEvent.Set();
        Assert.True(show.WaitOne(1000));
        Assert.Equal("Local\\MiniFaner.UI", UiSyncObjects.MutexName);
        Assert.Equal("Local\\MiniFaner.Show", UiSyncObjects.ShowEventName);
    }

    [Fact]
    public void SignalOutcomeDistinguishesRunningInstance()
    {
        string suffix = Guid.NewGuid().ToString("N");
        string mutexName = "Local\\MiniFaner.Signal." + suffix;
        string eventName = "Local\\MiniFaner.SignalEvent." + suffix;
        Assert.Equal(InstanceSignal.NoInstance, UiSyncObjects.TrySignalRunningInstance(mutexName, eventName));
        using Mutex mutex = UiSyncObjects.CreateMutex(mutexName, out bool created);
        using EventWaitHandle show = UiSyncObjects.CreateShowEvent(eventName, out bool eventCreated);
        Assert.True(created);
        Assert.True(eventCreated);
        Assert.Equal(InstanceSignal.Signaled, UiSyncObjects.TrySignalRunningInstance(mutexName, eventName));
        Assert.True(show.WaitOne(1000));
    }

    [Fact]
    public void CachedValueHonoursLifetimeAndInvalidation()
    {
        int probes = 0;
        long now = 1000;
        CachedBoolean cached = new(
            () =>
            {
                probes++;
                return probes % 2 == 1;
            },
            () => now,
            3000);
        Assert.True(cached.Value);
        Assert.True(cached.Value);
        Assert.Equal(1, probes);
        now += 2999;
        Assert.True(cached.Value);
        Assert.Equal(1, probes);
        now += 1;
        Assert.False(cached.Value);
        Assert.Equal(2, probes);
        cached.Invalidate();
        Assert.True(cached.Value);
        Assert.Equal(3, probes);
    }
}
