using System.Runtime.InteropServices;

namespace VrTableManager.Services;

/// <summary>
/// What <see cref="PinmameInfo"/> and <see cref="RomAudio"/> share of libpinmame (VPX's pinmame64.dll):
/// the config struct, the call that takes it, and looking up an exported function.
/// </summary>
internal static class LibPinmame
{
    // libpinmame.h: PinmameConfig. Callbacks left null are not used.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Ansi)]
    internal struct Config
    {
        public int AudioFormat, // 0: 16-bit
            SampleRate;

        [MarshalAs(UnmanagedType.ByValTStr, SizeConst = 512)]
        public string VpmPath;
        public IntPtr OnStateUpdated,
            OnDisplayAvailable,
            OnDisplayUpdated,
            OnAudioAvailable,
            OnAudioUpdated,
            OnMechAvailable,
            OnMechUpdated,
            OnSolenoidUpdated,
            OnConsoleDataUpdated,
            IsKeyPressed,
            OnLogMessage,
            OnSoundCommand;
    }

    [UnmanagedFunctionPointer(CallingConvention.Cdecl)]
    internal delegate void SetConfigFn(ref Config config);

    /// <summary>An exported function of the loaded library as a delegate.</summary>
    internal static T Fn<T>(IntPtr lib, string name)
        where T : Delegate =>
        Marshal.GetDelegateForFunctionPointer<T>(NativeLibrary.GetExport(lib, name));
}
