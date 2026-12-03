// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using System.Runtime.InteropServices;
using Chippi.Core.Diagnostics;

namespace Chippi.Features.Finder.Shell;

/// <summary>How a file change ended: done, cancelled by the user in Windows' own dialog, or failed.</summary>
public enum FileOpOutcome { Done, Cancelled, Failed }

/// <summary>A file change's outcome, and what it made (a new folder's or a zip's path), when it made one.</summary>
public sealed record FileOpResult(FileOpOutcome Outcome, string? Made = null)
{
    public static readonly FileOpResult Done = new(FileOpOutcome.Done);

    public static readonly FileOpResult Failed = new(FileOpOutcome.Failed);
}

/// <summary>
/// Every file change Finder makes. The real one is Windows' own Shell (<see cref="ShellFileOps"/>), so conflicts,
/// progress and admin prompts are Windows'; tests pass a fake and change nothing.
/// </summary>
public interface IFileOps
{
    Task<FileOpResult> CopyAsync(IReadOnlyList<string> items, string folder, nint owner);

    Task<FileOpResult> MoveAsync(IReadOnlyList<string> items, string folder, nint owner);

    Task<FileOpResult> RenameAsync(string item, string name, nint owner);

    Task<FileOpResult> NewFolderAsync(string folder, nint owner);

    /// <summary>To the Recycle Bin, never deleted outright: an item Windows would delete instead fails the whole change.</summary>
    Task<FileOpResult> RecycleAsync(IReadOnlyList<string> items, nint owner);

    /// <summary>Through the Shell's own zip handler (Send to › Compressed (zipped) folder).</summary>
    Task<FileOpResult> CompressAsync(IReadOnlyList<string> items, nint owner);
}

/// <summary>
/// File changes through <c>IFileOperation</c> with <c>FOF_ALLOWUNDO | FOFX_ADDUNDORECORD</c>, each on an STA thread of its
/// own so a long copy never holds Finder's window.
/// </summary>
public sealed class ShellFileOps : IFileOps
{
    private const uint FOF_RENAMEONCOLLISION = 0x8, FOF_NOCONFIRMATION = 0x10, FOF_ALLOWUNDO = 0x40, FOF_WANTNUKEWARNING = 0x4000,
        FOFX_RECYCLEONDELETE = 0x80000, FOFX_ADDUNDORECORD = 0x20000000;
    private const uint Undoable = FOF_ALLOWUNDO | FOFX_ADDUNDORECORD;
    private const int E_ABORT = unchecked((int)0x80004004), COPYENGINE_E_USER_CANCELLED = unchecked((int)0x80270000);
    private const uint TSF_DELETE_RECYCLE_IF_POSSIBLE = 0x80;

    private static readonly Guid FileOperationClass = new("3ad05575-8857-4850-9277-11b85bdb8e09");

    public Task<FileOpResult> CopyAsync(IReadOnlyList<string> items, string folder, nint owner) =>
        Run(owner, Undoable | FOF_RENAMEONCOLLISION, (op, sink) =>
        {
            var target = Item(folder);
            foreach (string path in items)
                Check(op.CopyItem(Item(path), target, null, sink));
        });

    public Task<FileOpResult> MoveAsync(IReadOnlyList<string> items, string folder, nint owner) =>
        Run(owner, Undoable, (op, sink) =>
        {
            var target = Item(folder);
            foreach (string path in items)
                Check(op.MoveItem(Item(path), target, null, sink));
        });

    public Task<FileOpResult> RenameAsync(string item, string name, nint owner) =>
        Run(owner, Undoable, (op, sink) => Check(op.RenameItem(Item(item), name, sink)));

    public Task<FileOpResult> NewFolderAsync(string folder, nint owner) =>
        Run(owner, Undoable | FOF_RENAMEONCOLLISION, (op, sink) =>
            Check(op.NewItem(Item(folder), ShellNative.FILE_ATTRIBUTE_DIRECTORY, "New folder", null, sink)));

    public Task<FileOpResult> RecycleAsync(IReadOnlyList<string> items, nint owner) =>
        Run(owner, Undoable | FOFX_RECYCLEONDELETE | FOF_NOCONFIRMATION | FOF_WANTNUKEWARNING, (op, sink) =>
        {
            sink.RecycleOnly = true;
            foreach (string path in items)
                Check(op.DeleteItem(Item(path), sink));
        });

    public Task<FileOpResult> CompressAsync(IReadOnlyList<string> items, nint owner) =>
        Sta(() => ZipSendTo.Compress(items) is { } zip ? new FileOpResult(FileOpOutcome.Done, zip) : FileOpResult.Failed);

    private static Task<FileOpResult> Run(nint owner, uint flags, Action<IFileOperation, Sink> queue) => Sta(() =>
    {
        var op = (IFileOperation)Activator.CreateInstance(Type.GetTypeFromCLSID(FileOperationClass, throwOnError: true)!)!;
        var sink = new Sink();
        try
        {
            Check(op.SetOperationFlags(flags));
            if (owner != 0)
                Check(op.SetOwnerWindow(owner));
            queue(op, sink);
            int done = op.PerformOperations();
            Check(op.GetAnyOperationsAborted(out bool aborted));
            if (sink.Refused)
                return FileOpResult.Failed;
            if (done == COPYENGINE_E_USER_CANCELLED || done == E_ABORT || aborted)
                return new FileOpResult(FileOpOutcome.Cancelled);
            Check(done);
            return new FileOpResult(FileOpOutcome.Done, sink.Made);
        }
        finally { Marshal.FinalReleaseComObject(op); }
    });

    private static Task<FileOpResult> Sta(Func<FileOpResult> work)
    {
        var done = new TaskCompletionSource<FileOpResult>(TaskCreationOptions.RunContinuationsAsynchronously);
        var thread = new Thread(() =>
        {
            try { done.SetResult(work()); }
            catch (Exception ex) when (ex is COMException or FileNotFoundException or DirectoryNotFoundException or ArgumentException or UnauthorizedAccessException)
            {
                Log.Warn("Finder: a file change failed", ex);
                done.SetResult(FileOpResult.Failed);
            }
            catch (Exception ex) { done.SetException(ex); }
        }) { IsBackground = true, Name = "Finder file change" };
        thread.SetApartmentState(ApartmentState.STA);
        thread.Start();
        return done.Task;
    }

    private static ShellNative.IShellItem Item(string path)
    {
        int hr = ShellNative.SHCreateItemFromParsingName(path, 0, typeof(ShellNative.IShellItem).GUID, out object item);
        if (hr != 0)
            throw new FileNotFoundException("Item not found", path);
        return (ShellNative.IShellItem)item;
    }

    private static void Check(int hr)
    {
        if (hr < 0)
            Marshal.ThrowExceptionForHR(hr);
    }

    internal static string? PathOf(ShellNative.IShellItem? item)
    {
        if (item is null || item.GetDisplayName(0x80058000 /* SIGDN_FILESYSPATH */, out nint name) != 0)
            return null;
        try { return Marshal.PtrToStringUni(name); }
        finally { Marshal.FreeCoTaskMem(name); }
    }

    /// <summary>
    /// Hears each step. For a recycle it refuses any item Windows would delete instead of recycling (no
    /// <c>TSF_DELETE_RECYCLE_IF_POSSIBLE</c>: a drive without a Recycle Bin, an item too big for it), so nothing is ever
    /// deleted outright; the change then fails as "Recycle failed".
    /// </summary>
    [ComVisible(true)]
    private sealed class Sink : IFileOperationProgressSink
    {
        public bool RecycleOnly { get; set; }

        public bool Refused { get; private set; }

        public string? Made { get; private set; }

        public int StartOperations() => 0;
        public int FinishOperations(int result) => 0;
        public int PreRenameItem(uint flags, ShellNative.IShellItem item, string? newName) => 0;
        public int PostRenameItem(uint flags, ShellNative.IShellItem item, string? newName, int result, ShellNative.IShellItem? created) => 0;
        public int PreMoveItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, string? newName) => 0;
        public int PostMoveItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, string? newName, int result, ShellNative.IShellItem? created) => 0;
        public int PreCopyItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, string? newName) => 0;
        public int PostCopyItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, string? newName, int result, ShellNative.IShellItem? created) => 0;

        public int PreDeleteItem(uint flags, ShellNative.IShellItem item)
        {
            if (RecycleOnly && (flags & TSF_DELETE_RECYCLE_IF_POSSIBLE) == 0)
            {
                Refused = true;
                return E_ABORT;
            }
            return 0;
        }

        public int PostDeleteItem(uint flags, ShellNative.IShellItem item, int result, ShellNative.IShellItem? created) => 0;
        public int PreNewItem(uint flags, ShellNative.IShellItem folder, string? newName) => 0;

        public int PostNewItem(uint flags, ShellNative.IShellItem folder, string? newName, string? template, uint attributes, int result, ShellNative.IShellItem? created)
        {
            if (result >= 0)
                Made = PathOf(created);
            return 0;
        }

        public int UpdateProgress(uint total, uint done) => 0;
        public int ResetTimer() => 0;
        public int PauseTimer() => 0;
        public int ResumeTimer() => 0;
    }

    [ComImport, Guid("947aab5f-0a5c-4c13-b4d6-4bf7836fc9f8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    private interface IFileOperation
    {
        [PreserveSig] int Advise(IFileOperationProgressSink sink, out uint cookie);
        [PreserveSig] int Unadvise(uint cookie);
        [PreserveSig] int SetOperationFlags(uint flags);
        [PreserveSig] int SetProgressMessage([MarshalAs(UnmanagedType.LPWStr)] string message);
        [PreserveSig] int SetProgressDialog(nint dialog);
        [PreserveSig] int SetProperties(nint properties);
        [PreserveSig] int SetOwnerWindow(nint owner);
        [PreserveSig] int ApplyPropertiesToItem(ShellNative.IShellItem item);
        [PreserveSig] int ApplyPropertiesToItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        [PreserveSig] int RenameItem(ShellNative.IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string newName, IFileOperationProgressSink? sink);
        [PreserveSig] int RenameItems([MarshalAs(UnmanagedType.IUnknown)] object items, [MarshalAs(UnmanagedType.LPWStr)] string newName);
        [PreserveSig] int MoveItem(ShellNative.IShellItem item, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, IFileOperationProgressSink? sink);
        [PreserveSig] int MoveItems([MarshalAs(UnmanagedType.IUnknown)] object items, ShellNative.IShellItem folder);
        [PreserveSig] int CopyItem(ShellNative.IShellItem item, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? copyName, IFileOperationProgressSink? sink);
        [PreserveSig] int CopyItems([MarshalAs(UnmanagedType.IUnknown)] object items, ShellNative.IShellItem folder);
        [PreserveSig] int DeleteItem(ShellNative.IShellItem item, IFileOperationProgressSink? sink);
        [PreserveSig] int DeleteItems([MarshalAs(UnmanagedType.IUnknown)] object items);
        [PreserveSig] int NewItem(ShellNative.IShellItem folder, uint attributes, [MarshalAs(UnmanagedType.LPWStr)] string name, [MarshalAs(UnmanagedType.LPWStr)] string? template, IFileOperationProgressSink? sink);
        [PreserveSig] int PerformOperations();
        [PreserveSig] int GetAnyOperationsAborted([MarshalAs(UnmanagedType.Bool)] out bool aborted);
    }

    [ComImport, Guid("04b0f1a7-9490-44bc-96e1-4296a31252e2"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    internal interface IFileOperationProgressSink
    {
        [PreserveSig] int StartOperations();
        [PreserveSig] int FinishOperations(int result);
        [PreserveSig] int PreRenameItem(uint flags, ShellNative.IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostRenameItem(uint flags, ShellNative.IShellItem item, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, ShellNative.IShellItem? created);
        [PreserveSig] int PreMoveItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostMoveItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, ShellNative.IShellItem? created);
        [PreserveSig] int PreCopyItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostCopyItem(uint flags, ShellNative.IShellItem item, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, int result, ShellNative.IShellItem? created);
        [PreserveSig] int PreDeleteItem(uint flags, ShellNative.IShellItem item);
        [PreserveSig] int PostDeleteItem(uint flags, ShellNative.IShellItem item, int result, ShellNative.IShellItem? created);
        [PreserveSig] int PreNewItem(uint flags, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName);
        [PreserveSig] int PostNewItem(uint flags, ShellNative.IShellItem folder, [MarshalAs(UnmanagedType.LPWStr)] string? newName, [MarshalAs(UnmanagedType.LPWStr)] string? template, uint attributes, int result, ShellNative.IShellItem? created);
        [PreserveSig] int UpdateProgress(uint total, uint done);
        [PreserveSig] int ResetTimer();
        [PreserveSig] int PauseTimer();
        [PreserveSig] int ResumeTimer();
    }
}
