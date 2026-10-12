using System.Runtime.InteropServices;

namespace FuzzyExplore.Shell;

/// <summary>
/// MSIX (Microsoft Store) package identity, plus the two WinRT APIs the app needs when it runs packaged:
/// <c>StartupTask</c> (start at sign-in) and <c>AppInstance.GetActivatedEventArgs</c> (was this a sign-in launch?).
/// They are called through the raw WinRT ABI so the app doesn't carry the ~25 MB Windows SDK projection.
/// Interface IDs and vtable order come from Windows.ApplicationModel.winmd.
/// </summary>
internal static unsafe class AppPackage
{
    /// <summary>Must match the TaskId of the windows.startupTask extension in msix\AppxManifest.xml.</summary>
    public const string StartupTaskId = "FuzzyExploreStartup";

    public enum StartupState { Unknown = -1, Disabled = 0, DisabledByUser = 1, Enabled = 2, DisabledByPolicy = 3, EnabledByPolicy = 4 }

    private static readonly Lazy<string?> s_familyName = new(ReadFamilyName);

    public static bool IsPackaged => s_familyName.Value != null;

    public static string? FamilyName => s_familyName.Value;

    /// <summary>The package's own data folder (real path, visible to other apps such as Notepad).</summary>
    public static string? LocalCacheFolder => IsPackaged
        ? Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Packages", FamilyName!, "LocalCache")
        : null;

    private static string? ReadFamilyName()
    {
        try
        {
            int length = 0;
            if (GetCurrentPackageFamilyName(ref length, null) != ERROR_INSUFFICIENT_BUFFER || length == 0)
                return null; // APPMODEL_ERROR_NO_PACKAGE: running unpackaged
            char* buffer = stackalloc char[length];
            return GetCurrentPackageFamilyName(ref length, buffer) == 0 ? new string(buffer, 0, length - 1) : null;
        }
        catch (EntryPointNotFoundException)
        {
            return null;
        }
    }

    // ---- StartupTask ---------------------------------------------------------------------------

    public static StartupState GetStartupState()
    {
        IntPtr task = GetStartupTask();
        if (task == IntPtr.Zero) return StartupState.Unknown;
        try
        {
            int state;
            return Call(task, 8 /*get_State*/, &state) >= 0 ? (StartupState)state : StartupState.Unknown;
        }
        finally { Marshal.Release(task); }
    }

    /// <summary>Enables start-at-sign-in. Returns the resulting state (DisabledByUser means only the user can turn it back on).</summary>
    public static StartupState EnableStartup()
    {
        IntPtr task = GetStartupTask();
        if (task == IntPtr.Zero) return StartupState.Unknown;
        try
        {
            IntPtr op;
            if (Call(task, 6 /*RequestEnableAsync*/, &op) < 0) return StartupState.Unknown;
            try
            {
                int state;
                return Await(op) && Call(op, 8 /*GetResults*/, &state) >= 0 ? (StartupState)state : StartupState.Unknown;
            }
            finally { Marshal.Release(op); }
        }
        finally { Marshal.Release(task); }
    }

    public static bool DisableStartup()
    {
        IntPtr task = GetStartupTask();
        if (task == IntPtr.Zero) return false;
        try { return ((delegate* unmanaged[Stdcall]<IntPtr, int>)Vtbl(task)[7 /*Disable*/])(task) >= 0; }
        finally { Marshal.Release(task); }
    }

    private static IntPtr GetStartupTask()
    {
        if (!IsPackaged) return IntPtr.Zero;
        IntPtr statics = GetFactory("Windows.ApplicationModel.StartupTask", IID_IStartupTaskStatics);
        if (statics == IntPtr.Zero) return IntPtr.Zero;
        IntPtr id = IntPtr.Zero, op = IntPtr.Zero;
        try
        {
            if (WindowsCreateString(StartupTaskId, StartupTaskId.Length, out id) < 0) return IntPtr.Zero;
            if (((delegate* unmanaged[Stdcall]<IntPtr, IntPtr, IntPtr*, int>)Vtbl(statics)[7 /*GetAsync*/])(statics, id, &op) < 0)
                return IntPtr.Zero;
            IntPtr task;
            return Await(op) && Call(op, 8 /*GetResults*/, &task) >= 0 ? task : IntPtr.Zero;
        }
        finally
        {
            if (op != IntPtr.Zero) Marshal.Release(op);
            if (id != IntPtr.Zero) WindowsDeleteString(id);
            Marshal.Release(statics);
        }
    }

    // ---- activation ----------------------------------------------------------------------------

    /// <summary>True when Windows started the packaged app through its startup task (at sign-in).</summary>
    public static bool LaunchedByStartupTask()
    {
        if (!IsPackaged) return false;
        IntPtr statics = GetFactory("Windows.ApplicationModel.AppInstance", IID_IAppInstanceStatics);
        if (statics == IntPtr.Zero) return false;
        try
        {
            IntPtr args;
            if (Call(statics, 7 /*GetActivatedEventArgs*/, &args) < 0 || args == IntPtr.Zero) return false;
            try
            {
                int kind;
                return Call(args, 6 /*get_Kind*/, &kind) >= 0 && kind == ActivationKindStartupTask;
            }
            finally { Marshal.Release(args); }
        }
        catch { return false; }
        finally { Marshal.Release(statics); }
    }

    // ---- WinRT ABI plumbing --------------------------------------------------------------------

    private const int ERROR_INSUFFICIENT_BUFFER = 122;
    private const int ActivationKindStartupTask = 1020;
    private static readonly Guid IID_IStartupTaskStatics = new("EE5B60BD-A148-41A7-B26E-E8B88A1E62F8");
    private static readonly Guid IID_IAppInstanceStatics = new("9D11E77F-9EA6-47AF-A6EC-46784C5BA254");
    private static readonly Guid IID_IAsyncInfo = new("00000036-0000-0000-C000-000000000046");

    private static void** Vtbl(IntPtr obj) => *(void***)obj;

    /// <summary>Calls a method whose only argument is an out pointer (getters, GetResults, ...).</summary>
    private static int Call<T>(IntPtr obj, int slot, T* result) where T : unmanaged =>
        ((delegate* unmanaged[Stdcall]<IntPtr, T*, int>)Vtbl(obj)[slot])(obj, result);

    private static IntPtr GetFactory(string className, Guid iid)
    {
        if (WindowsCreateString(className, className.Length, out var name) < 0) return IntPtr.Zero;
        try { return RoGetActivationFactory(name, ref iid, out var factory) >= 0 ? factory : IntPtr.Zero; }
        finally { WindowsDeleteString(name); }
    }

    /// <summary>Waits for an IAsyncOperation by polling IAsyncInfo.Status (these operations finish in milliseconds).</summary>
    private static bool Await(IntPtr operation)
    {
        var iid = IID_IAsyncInfo;
        if (Marshal.QueryInterface(operation, in iid, out var info) < 0) return false;
        try
        {
            var deadline = Environment.TickCount64 + 5000;
            while (true)
            {
                int status; // 0 Started, 1 Completed, 2 Canceled, 3 Error
                if (Call(info, 7 /*get_Status*/, &status) < 0) return false;
                if (status != 0) return status == 1;
                if (Environment.TickCount64 > deadline) return false;
                Thread.Sleep(1);
            }
        }
        finally { Marshal.Release(info); }
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode)]
    private static extern int GetCurrentPackageFamilyName(ref int length, char* name);

    [DllImport("combase.dll", CharSet = CharSet.Unicode)]
    private static extern int WindowsCreateString(string source, int length, out IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int WindowsDeleteString(IntPtr hstring);

    [DllImport("combase.dll")]
    private static extern int RoGetActivationFactory(IntPtr activatableClassId, ref Guid iid, out IntPtr factory);
}
