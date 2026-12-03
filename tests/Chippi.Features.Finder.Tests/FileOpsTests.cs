// SPDX-License-Identifier: GPL-3.0-or-later
// Copyright (C) Chippi contributors

using System.IO;
using Chippi.Features.Finder.Shell;

namespace Chippi.Features.Finder.Tests;

/// <summary>The Shell's own file operation on a temp folder: nothing outside it is touched, nothing is recycled.</summary>
public sealed class FileOpsTests : IDisposable
{
    private readonly string _root = Directory.CreateTempSubdirectory("finder-ops-").FullName;
    private readonly ShellFileOps _ops = new();

    public void Dispose() => Directory.Delete(_root, recursive: true);

    [Fact]
    public async Task New_folder_copy_rename_and_move_go_through_the_shell()
    {
        var made = await _ops.NewFolderAsync(_root, 0);
        Assert.Equal(FileOpOutcome.Done, made.Outcome);
        Assert.Equal(Path.Combine(_root, "New folder"), made.Made);
        Assert.True(Directory.Exists(made.Made));
        Assert.Equal(Path.Combine(_root, "New folder (2)"), (await _ops.NewFolderAsync(_root, 0)).Made);

        string file = Path.Combine(_root, "a.txt");
        File.WriteAllText(file, "a");
        Assert.Equal(FileOpOutcome.Done, (await _ops.CopyAsync([file], _root, 0)).Outcome); // beside itself: renamed
        Assert.Equal(2, Directory.GetFiles(_root, "a*.txt").Length);

        Assert.Equal(FileOpOutcome.Done, (await _ops.RenameAsync(file, "b.txt", 0)).Outcome);
        Assert.True(File.Exists(Path.Combine(_root, "b.txt")));

        Assert.Equal(FileOpOutcome.Done, (await _ops.MoveAsync([Path.Combine(_root, "b.txt")], made.Made!, 0)).Outcome);
        Assert.True(File.Exists(Path.Combine(made.Made!, "b.txt")));
    }

    [Fact]
    public async Task A_missing_item_fails()
    {
        var result = await _ops.RenameAsync(Path.Combine(_root, "gone.txt"), "x.txt", 0);
        Assert.Equal(FileOpOutcome.Failed, result.Outcome);
    }
}
