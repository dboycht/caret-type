using System;
using System.Runtime.InteropServices;

// TSF profile activation approach and interop declarations are adapted from
// ImeBind (C#): https://github.com/zql70/imebind-csharp (MIT License,
// Copyright (c) 2026 zql70). See THIRD-PARTY-NOTICES.md.

internal struct InputMethodProfile
{
    internal uint ProfileType;
    internal ushort LanguageId;
    internal Guid ServiceId;
    internal Guid ProfileId;
    internal IntPtr Hkl;
}

[StructLayout(LayoutKind.Explicit)]
internal struct TfInputProcessorProfileData
{
    [FieldOffset(0)] public uint dwProfileType;
    [FieldOffset(4)] public ushort langid;
    [FieldOffset(8)] public Guid clsid;
    [FieldOffset(24)] public Guid guidProfile;
    [FieldOffset(40)] public Guid catid;
    [FieldOffset(56)] public IntPtr hklSubstitute;
    [FieldOffset(64)] public uint dwCaps;
    [FieldOffset(72)] public IntPtr hkl;
    [FieldOffset(80)] public uint dwFlags;
}

[ComImport, Guid("33C53A50-F456-4884-B049-85FD643ECFED")]
internal class TfInputProcessorProfilesClass { }

[ComImport, Guid("71C6E74D-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface IEnumTfInputProcessorProfiles
{
    [PreserveSig] int Clone(out IntPtr ppEnum);
    [PreserveSig] int Next(uint ulCount, [Out, MarshalAs(UnmanagedType.LPArray)] TfInputProcessorProfileData[] pProfile, out uint pcFetch);
    [PreserveSig] int Reset();
    [PreserveSig] int Skip(uint ulCount);
}

[ComImport, Guid("1F02B6C5-7842-4EE6-8A0B-9A24183A95CA"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITfInputProcessorProfiles
{
    [PreserveSig] int Register(ref Guid rclsid);
    [PreserveSig] int Unregister(ref Guid rclsid);
    [PreserveSig] int AddLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guid, IntPtr desc, uint cchDesc, IntPtr file, uint cchFile, IntPtr hkl);
    [PreserveSig] int RemoveLanguageProfile(ref Guid rclsid, ushort langid, ref Guid guid);
    [PreserveSig] int EnumInputProcessorInfo(out IntPtr pEnum);
    [PreserveSig] int GetDefaultLanguageProfile(ushort langid, ref Guid catid, out Guid clsid, out Guid guid);
    [PreserveSig] int SetDefaultLanguageProfile(ushort langid, ref Guid clsid, ref Guid guid);
    [PreserveSig] int ActivateLanguageProfile(ref Guid clsid, ushort langid, ref Guid guid);
    [PreserveSig] int GetActiveLanguageProfile(ref Guid clsid, out ushort langid, out Guid guid);
    [PreserveSig] int GetLanguageProfileDescription(ref Guid clsid, ushort langid, ref Guid guid, out IntPtr desc);
    [PreserveSig] int GetCurrentLanguage(out ushort langid);
    [PreserveSig] int ChangeCurrentLanguage(ushort langid);
    [PreserveSig] int GetLanguageList(out IntPtr ppLangId, out uint pulCount);
}

[ComImport, Guid("71C6E74C-0F28-11D8-A82A-00065B84435C"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
internal interface ITfInputProcessorProfileMgr
{
    [PreserveSig] int ActivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
    [PreserveSig] int DeactivateProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, uint dwFlags);
    [PreserveSig] int GetProfile(uint dwProfileType, ushort langid, ref Guid clsid, ref Guid guidProfile, IntPtr hkl, IntPtr ppProfile);
    [PreserveSig] int EnumProfiles(ushort langid, out IEnumTfInputProcessorProfiles pEnum);
    [PreserveSig] int ReleaseInputProcessor(ref Guid clsid, uint dwFlags);
    [PreserveSig] int RegisterProfile(ref Guid clsid, ushort langid, ref Guid guid, IntPtr desc, uint cchDesc, IntPtr icon, uint cchIcon, IntPtr hkl, uint prefLayout, int enabledByDefault, uint dwFlags);
    [PreserveSig] int UnregisterProfile(ref Guid clsid, uint dwFlags);
    [PreserveSig] int GetActiveProfile(ref Guid catid, ref TfInputProcessorProfileData profile);
}

internal sealed class InputMethodSwitcher
{
    internal const uint ProfileTypeInputProcessor = 1;
    internal const uint ProfileTypeKeyboardLayout = 2;
    internal const ushort LanguageChineseSimplified = 0x0804;
    internal const ushort LanguageEnglishUnitedStates = 0x0409;
    const uint FlagForProcess = 0x10000000;
    const uint FlagForSession = 0x20000000;
    static readonly Guid KeyboardCategory = new Guid("34745C63-B2F0-4784-8B67-5E12C8701A31");
    static readonly Guid CaretTypeService = new Guid("86d76c49-4019-45d4-b9bd-838105d87acb");
    static readonly Guid CaretTypeProfile = new Guid("9ddf9245-423d-4d06-931a-01982b11f048");
    readonly ITfInputProcessorProfiles profiles;
    readonly ITfInputProcessorProfileMgr manager;

    internal InputMethodSwitcher()
    {
        object raw = new TfInputProcessorProfilesClass();
        profiles = (ITfInputProcessorProfiles)raw;
        manager = (ITfInputProcessorProfileMgr)raw;
    }

    internal int GetActiveProfile(out InputMethodProfile profile)
    {
        profile = new InputMethodProfile();
        TfInputProcessorProfileData data = new TfInputProcessorProfileData();
        Guid category = KeyboardCategory;
        int hr = manager.GetActiveProfile(ref category, ref data);
        if (hr != 0) return hr;
        profile.ProfileType = data.dwProfileType;
        profile.LanguageId = data.langid;
        profile.ServiceId = data.clsid;
        profile.ProfileId = data.guidProfile;
        profile.Hkl = data.hkl;
        return 0;
    }

    internal static bool IsCaretType(InputMethodProfile profile)
    {
        return profile.ProfileType == ProfileTypeInputProcessor &&
            profile.ServiceId == CaretTypeService && profile.ProfileId == CaretTypeProfile;
    }

    internal bool TryActivateCaretType(out InputMethodProfile previous, out bool changed, out int error)
    {
        previous = new InputMethodProfile();
        changed = false;
        InputMethodProfile current;
        error = GetActiveProfile(out current);
        if (error != 0) return false;
        previous = current;
        if (IsCaretType(current)) return true;
        ushort first = current.LanguageId == LanguageEnglishUnitedStates
            ? LanguageEnglishUnitedStates : LanguageChineseSimplified;
        ushort second = first == LanguageChineseSimplified
            ? LanguageEnglishUnitedStates : LanguageChineseSimplified;
        error = ActivateCaretType(first);
        if (error != 0) error = ActivateCaretType(second);
        if (error != 0) return false;
        changed = true;
        return true;
    }

    internal int Restore(InputMethodProfile profile)
    {
        if (profile.ProfileType == ProfileTypeInputProcessor)
        {
            try { profiles.ChangeCurrentLanguage(profile.LanguageId); } catch (Exception) { }
            Guid service = profile.ServiceId;
            Guid profileId = profile.ProfileId;
            return manager.ActivateProfile(ProfileTypeInputProcessor, profile.LanguageId,
                ref service, ref profileId, IntPtr.Zero, FlagForProcess | FlagForSession);
        }
        if (profile.ProfileType == ProfileTypeKeyboardLayout)
        {
            try { profiles.ChangeCurrentLanguage(profile.LanguageId); } catch (Exception) { }
            Guid empty = Guid.Empty;
            return manager.ActivateProfile(ProfileTypeKeyboardLayout, profile.LanguageId,
                ref empty, ref empty, profile.Hkl, FlagForProcess | FlagForSession);
        }
        return unchecked((int)0x80070057);
    }

    int ActivateCaretType(ushort language)
    {
        try { profiles.ChangeCurrentLanguage(language); } catch (Exception) { }
        Guid service = CaretTypeService;
        Guid profile = CaretTypeProfile;
        return manager.ActivateProfile(ProfileTypeInputProcessor, language,
            ref service, ref profile, IntPtr.Zero, FlagForProcess | FlagForSession);
    }
}
