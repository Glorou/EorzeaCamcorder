using System.Runtime.InteropServices;
using FFXIVClientStructs.FFXIV.Client.Graphics.Kernel;

namespace EorzeaCamcorder.Recording.Helpers;

[StructLayout(LayoutKind.Explicit)]
public unsafe struct ImmediateContextEx
{
    [FieldOffset(0)]
    public ImmediateContext _;

    /// <summary>
    /// Determines if DeviceX11.PostTick skips ProcessCommands or not.
    /// Not much more is known about this at the moment.
    /// </summary>
    [FieldOffset(0x18)]
    public nint IfNonZeroSkipPostTickProcess;
}
