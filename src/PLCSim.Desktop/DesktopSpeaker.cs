// SPDX-License-Identifier: MIT
// Copyright (c) 2026 Brian Fiegel.

using System.Runtime.InteropServices;
using System.Runtime.Versioning;
using PLCSim.App;

namespace PLCSim.Desktop;

/// <summary>Plays the buzzer's tone with what the system has: PlaySound on Windows and NSSound on a Mac. Both play inside this
/// process, so the sound ends with it.</summary>
internal static class DesktopSpeaker
{
    /// <summary>The speaker for this system, or null where there is none (Linux).</summary>
    public static ISpeaker? Create() => OperatingSystem.IsWindows() ? new WindowsSpeaker() : OperatingSystem.IsMacOS() ? new MacSpeaker() : null;

    [SupportedOSPlatform("windows")]
    private sealed class WindowsSpeaker : ISpeaker
    {
        private const uint Async = 0x1, NoDefault = 0x2, Memory = 0x4, Loop = 0x8;

        /// <summary>The tone, outside the managed heap, since Windows reads it while it plays.</summary>
        private nint tone;

        public void Start()
        {
            if (0 == tone)
            {
                byte[] wav = Sounder.Tone();
                tone = Marshal.AllocHGlobal(wav.Length);
                Marshal.Copy(wav, 0, tone, wav.Length);
            }
            PlaySound(tone, 0, Async | NoDefault | Memory | Loop);
        }

        public void Stop() => PlaySound(0, 0, 0);

        [DllImport("winmm.dll", EntryPoint = "PlaySoundW")]
        private static extern int PlaySound(nint sound, nint module, uint flags);
    }

    [SupportedOSPlatform("macos")]
    private sealed class MacSpeaker : ISpeaker
    {
        private const string ObjectiveC = "/usr/lib/libobjc.dylib";

        private nint sound;

        public void Start()
        {
            if (0 == sound)
            {
                NativeLibrary.Load("/System/Library/Frameworks/AppKit.framework/AppKit");
                byte[] wav = Sounder.Tone();
                nint data = SendBytes(Send(Class("NSData"), Selector("alloc")), Selector("initWithBytes:length:"), wav, (nuint)wav.Length);
                sound = SendObject(Send(Class("NSSound"), Selector("alloc")), Selector("initWithData:"), data);
                Send(data, Selector("release"));
                if (0 == sound)
                {
                    throw new InvalidOperationException("NSSound did not take the tone.");
                }
                SendFlag(sound, Selector("setLoops:"), 1);
            }
            Send(sound, Selector("play"));
        }

        public void Stop()
        {
            if (0 != sound)
            {
                Send(sound, Selector("stop"));
            }
        }

        [DllImport(ObjectiveC, EntryPoint = "objc_getClass")]
        private static extern nint Class([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(ObjectiveC, EntryPoint = "sel_registerName")]
        private static extern nint Selector([MarshalAs(UnmanagedType.LPUTF8Str)] string name);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern nint Send(nint target, nint selector);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern nint SendObject(nint target, nint selector, nint argument);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern void SendFlag(nint target, nint selector, sbyte argument);

        [DllImport(ObjectiveC, EntryPoint = "objc_msgSend")]
        private static extern nint SendBytes(nint target, nint selector, byte[] bytes, nuint length);
    }
}
