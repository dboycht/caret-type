using System;
using System.Diagnostics;
using System.IO;
using System.Reflection;
using System.Security;
using System.Security.Principal;
using System.Threading;
using Microsoft.Win32;

internal static class ImeSetup
{
    internal const string InstallArgument = "--install-input-method";
    internal const string UninstallArgument = "--uninstall-input-method";
    internal const string PackageResource = "CaretType.Tsf.x64.dll";
    const string ServiceId = "{86D76C49-4019-45D4-B9BD-838105D87ACB}";
    const string ServerKey = @"SOFTWARE\Classes\CLSID\" + ServiceId + @"\InprocServer32";
    const string ProfileKey = @"SOFTWARE\Microsoft\CTF\TIP\" + ServiceId;
    const string DllName = "CaretTypeTsf.dll";
    const string SetupLock = @"Global\CaretType.InputMethod.Setup";

    internal enum Result
    {
        Success, AdministratorRequired, Busy, AlreadyRegistered, PackageMissing,
        RegisterFailed, UnregisterFailed, FileInUse, CleanupPending, AccessDenied
    }

    internal sealed class State
    {
        public readonly string RegisteredFile;
        public readonly bool HasProfile;
        public readonly bool HasManagedFile;

        internal State(string registeredFile, bool hasProfile, bool hasManagedFile)
        {
            RegisteredFile = registeredFile;
            HasProfile = hasProfile;
            HasManagedFile = hasManagedFile;
        }

        internal bool HasRegistration { get { return HasProfile || !string.IsNullOrEmpty(RegisteredFile); } }
        internal bool Ready { get { return HasProfile && File.Exists(RegisteredFile); } }
    }

    static string InstallDirectory
    {
        get { return Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "CaretType.InputMethod"); }
    }

    static string InstalledDll { get { return Path.Combine(InstallDirectory, DllName); } }

    internal static bool HasPackage
    {
        get { return Assembly.GetExecutingAssembly().GetManifestResourceInfo(PackageResource) != null; }
    }

    internal static State ReadState()
    {
        using (RegistryKey machine = RegistryKey.OpenBaseKey(RegistryHive.LocalMachine, RegistryView.Registry64))
        using (RegistryKey server = machine.OpenSubKey(ServerKey))
        using (RegistryKey tip = machine.OpenSubKey(ProfileKey))
        {
            string path = server == null ? null : server.GetValue(null) as string;
            return new State(path, tip != null, File.Exists(InstalledDll));
        }
    }

    internal static Process StartElevated(bool install)
    {
        return Process.Start(new ProcessStartInfo(System.Windows.Forms.Application.ExecutablePath,
            install ? InstallArgument : UninstallArgument) {
            UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory
        });
    }

    internal static bool IsElevated()
    {
        using (WindowsIdentity identity = WindowsIdentity.GetCurrent())
            return new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator);
    }

    internal static Result RunElevated(bool install)
    {
        if (!IsElevated()) return Result.AdministratorRequired;
        try
        {
            using (var gate = new Mutex(false, SetupLock))
            {
                bool locked;
                try { locked = gate.WaitOne(0); }
                catch (AbandonedMutexException) { locked = true; }
                if (!locked) return Result.Busy;
                try { return install ? Install() : Uninstall(); }
                finally { gate.ReleaseMutex(); }
            }
        }
        catch (SecurityException) { return Result.AccessDenied; }
        catch (UnauthorizedAccessException) { return Result.AccessDenied; }
        catch (System.ComponentModel.Win32Exception) { return Result.AccessDenied; }
        catch (IOException) { return Result.FileInUse; }
    }

    static Result Install()
    {
        if (ReadState().HasRegistration) return Result.AlreadyRegistered;
        if (!HasPackage) return Result.PackageMissing;
        ExtractBundledDll();
        int code = RegisterDll(false);
        State state = ReadState();
        if (code == 0 && state.Ready) return Result.Success;
        if (!state.HasRegistration) RemoveManagedFile();
        return Result.RegisterFailed;
    }

    static Result Uninstall()
    {
        if (ReadState().HasRegistration)
        {
            if (!File.Exists(InstalledDll))
            {
                if (!HasPackage) return Result.PackageMissing;
                ExtractBundledDll();
            }
            VerifyInstallDirectory();
            // Use the trusted bundled/managed DLL. Legacy registration paths may point at a build folder.
            int code = RegisterDll(true);
            if (code != 0 || ReadState().HasRegistration) return Result.UnregisterFailed;
        }
        return RemoveManagedFile() ? Result.Success : Result.CleanupPending;
    }

    static void ExtractBundledDll()
    {
        Directory.CreateDirectory(InstallDirectory);
        VerifyInstallDirectory();
        string staging = Path.Combine(InstallDirectory, Guid.NewGuid().ToString("N") + ".tmp");
        try
        {
            using (Stream source = Assembly.GetExecutingAssembly().GetManifestResourceStream(PackageResource))
            using (var output = new FileStream(staging, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                source.CopyTo(output);
            if (File.Exists(InstalledDll)) File.Replace(staging, InstalledDll, null);
            else File.Move(staging, InstalledDll);
        }
        finally
        {
            if (File.Exists(staging)) File.Delete(staging);
        }
    }

    static void VerifyInstallDirectory()
    {
        if ((File.GetAttributes(InstallDirectory) & FileAttributes.ReparsePoint) != 0 ||
            (File.Exists(InstalledDll) && (File.GetAttributes(InstalledDll) & FileAttributes.ReparsePoint) != 0))
            throw new UnauthorizedAccessException("The CaretType system destination is redirected.");
    }

    static bool RemoveManagedFile()
    {
        if (!Directory.Exists(InstallDirectory)) return true;
        VerifyInstallDirectory();
        try { File.Delete(InstalledDll); }
        catch (IOException) { return false; }
        return true;
    }

    static int RegisterDll(bool unregister)
    {
        string path = Path.Combine(Environment.SystemDirectory, "regsvr32.exe");
        string args = (unregister ? "/u /s " : "/s ") + "\"" + InstalledDll + "\"";
        using (Process child = Process.Start(new ProcessStartInfo(path, args) {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Environment.SystemDirectory
        }))
        {
            if (child == null) return -1;
            child.WaitForExit();
            return child.ExitCode;
        }
    }
}
