using System.Buffers.Binary;
using System.Runtime.InteropServices;

namespace WacUI.Core.Tray;

/// <summary>Shell_NotifyIcon commands (NIM_*).</summary>
public enum NotifyIconCommand : uint
{
    Add = 0,
    Modify = 1,
    Delete = 2,
    SetFocus = 3,
    SetVersion = 4,
}

/// <summary>NOTIFYICONDATA.uFlags (NIF_*): which fields of the message are meaningful.</summary>
[Flags]
public enum NotifyIconFlags : uint
{
    None = 0,
    Message = 0x01,
    Icon = 0x02,
    Tip = 0x04,
    State = 0x08,
    Info = 0x10,
    Guid = 0x20,
    RealTime = 0x40,
    ShowTip = 0x80,
}

/// <summary>
/// One Shell_NotifyIcon call, as an application sends it to the window of class
/// Shell_TrayWnd: WM_COPYDATA with dwData = 1 and a SHELLTRAYDATA block. The block is the
/// same for 32- and 64-bit applications: handles are stored on 32 bits.
/// </summary>
public readonly record struct TrayMessage(
    NotifyIconCommand Command,
    nint Hwnd,
    uint Id,
    NotifyIconFlags Flags,
    uint CallbackMessage,
    nint Icon,
    string Tip,
    uint State,
    uint StateMask,
    uint Version,
    Guid? Guid)
{
    /// <summary>dwData of the WM_COPYDATA that carries a tray message.</summary>
    public const nuint CopyDataId = 1;

    /// <summary>First field of SHELLTRAYDATA.</summary>
    public const int Signature = 0x34753423;

    /// <summary>NIS_HIDDEN: the icon is registered but not shown.</summary>
    public const uint StateHidden = 0x1;

    // SHELLTRAYDATA: signature, command, then NOTIFYICONDATA with 32-bit handles.
    private const int NidOffset = 8;
    private const int HwndOffset = NidOffset + 4;
    private const int IdOffset = NidOffset + 8;
    private const int FlagsOffset = NidOffset + 12;
    private const int CallbackOffset = NidOffset + 16;
    private const int IconOffset = NidOffset + 20;
    private const int TipOffset = NidOffset + 24;
    private const int TipChars = 128;
    private const int StateOffset = TipOffset + TipChars * 2;
    private const int StateMaskOffset = StateOffset + 4;
    private const int VersionOffset = StateMaskOffset + 4 + 256 * 2;
    private const int GuidOffset = VersionOffset + 4 + 64 * 2 + 4;

    /// <summary>Size of a complete SHELLTRAYDATA block, in bytes.</summary>
    public const int Size = GuidOffset + 16 + 4;

    /// <summary>True if the icon is hidden by this message's state (meaningful with <see cref="NotifyIconFlags.State"/>).</summary>
    public bool? HiddenState =>
        Flags.HasFlag(NotifyIconFlags.State) && (StateMask & StateHidden) != 0 ? (State & StateHidden) != 0 : null;

    /// <summary>Reads a SHELLTRAYDATA block. False when it is too short or not a tray message.</summary>
    public static bool TryParse(ReadOnlySpan<byte> data, out TrayMessage message)
    {
        message = default;
        // Everything up to the GUID; older senders may stop before the balloon icon.
        if (data.Length < GuidOffset + 16 || ReadInt(data, 0) != Signature)
        {
            return false;
        }

        var command = (NotifyIconCommand)ReadUInt(data, 4);
        if (command > NotifyIconCommand.SetVersion)
        {
            return false;
        }

        var flags = (NotifyIconFlags)ReadUInt(data, FlagsOffset);
        message = new TrayMessage(
            command,
            // Handles are sign-extended from 32 bits, as between 32- and 64-bit processes.
            ReadInt(data, HwndOffset),
            ReadUInt(data, IdOffset),
            flags,
            ReadUInt(data, CallbackOffset),
            ReadInt(data, IconOffset),
            ReadString(data.Slice(TipOffset, TipChars * 2)),
            ReadUInt(data, StateOffset),
            ReadUInt(data, StateMaskOffset),
            ReadUInt(data, VersionOffset),
            flags.HasFlag(NotifyIconFlags.Guid) ? new Guid(data.Slice(GuidOffset, 16)) : null);
        return true;
    }

    /// <summary>Builds a SHELLTRAYDATA block (tests and diagnostics).</summary>
    public byte[] ToBytes()
    {
        var data = new byte[Size];
        var span = data.AsSpan();
        BinaryPrimitives.WriteInt32LittleEndian(span, Signature);
        BinaryPrimitives.WriteUInt32LittleEndian(span[4..], (uint)Command);
        BinaryPrimitives.WriteInt32LittleEndian(span[NidOffset..], Size - NidOffset);
        BinaryPrimitives.WriteInt32LittleEndian(span[HwndOffset..], (int)Hwnd);
        BinaryPrimitives.WriteUInt32LittleEndian(span[IdOffset..], Id);
        BinaryPrimitives.WriteUInt32LittleEndian(span[FlagsOffset..], (uint)Flags);
        BinaryPrimitives.WriteUInt32LittleEndian(span[CallbackOffset..], CallbackMessage);
        BinaryPrimitives.WriteInt32LittleEndian(span[IconOffset..], (int)Icon);
        var tip = (Tip ?? string.Empty).AsSpan();
        tip = tip[..Math.Min(tip.Length, TipChars - 1)];
        MemoryMarshal.AsBytes(tip).CopyTo(span[TipOffset..]);
        BinaryPrimitives.WriteUInt32LittleEndian(span[StateOffset..], State);
        BinaryPrimitives.WriteUInt32LittleEndian(span[StateMaskOffset..], StateMask);
        BinaryPrimitives.WriteUInt32LittleEndian(span[VersionOffset..], Version);
        Guid?.TryWriteBytes(span.Slice(GuidOffset, 16));
        return data;
    }

    private static int ReadInt(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadInt32LittleEndian(data[offset..]);

    private static uint ReadUInt(ReadOnlySpan<byte> data, int offset) => BinaryPrimitives.ReadUInt32LittleEndian(data[offset..]);

    private static string ReadString(ReadOnlySpan<byte> bytes)
    {
        var chars = MemoryMarshal.Cast<byte, char>(bytes);
        var end = chars.IndexOf('\0');
        return new string(end < 0 ? chars : chars[..end]);
    }
}
