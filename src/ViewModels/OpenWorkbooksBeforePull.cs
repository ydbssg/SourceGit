using System;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;

namespace SourceGit.ViewModels
{
    internal static class OpenWorkbooksBeforePull
    {
        public static async Task<bool> ConfirmAsync(Repository repo, Models.Branch branch, CancellationToken token)
        {
            if (!OperatingSystem.IsWindows())
                return true;

            var openPaths = await Native.ExcelWorkbooks.FindAsync();
            if (token.IsCancellationRequested)
                return false;

            var candidates = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var path in openPaths)
            {
                var relative = Path.GetRelativePath(repo.FullPath, path).Replace('\\', '/');
                if (!Path.IsPathRooted(relative) && relative != "." && relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal))
                    candidates.Add(relative, path);
            }

            if (candidates.Count == 0)
                return true;

            string[] trackedPaths;
            try
            {
                trackedPaths = await Commands.ReadRepositoryFile.ReadTrackedPathsAsync(repo.FullPath, candidates.Keys, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            catch (IOException e)
            {
                repo.SendNotification(App.Text("OpenWorkbooks.CheckFailed", e.Message), true);
                return false;
            }

            var workbooks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var relative in trackedPaths)
            {
                if (candidates.TryGetValue(relative, out var fullPath))
                    workbooks.TryAdd(fullPath, relative);
            }

            if (workbooks.Count == 0)
                return true;

            if (App.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
                return false;

            var dialog = new Views.OpenWorkbooksDialog(workbooks, Native.ExcelWorkbooks.CloseAsync);
            if (!await dialog.ShowDialog<bool>(owner) || token.IsCancellationRequested)
                return false;

            var current = await new Commands.QueryCurrentBranch(repo.FullPath).GetResultAsync();
            if (string.Equals(current, branch.IsDetachedHead ? string.Empty : branch.Name, StringComparison.Ordinal))
                return true;

            repo.SendNotification(App.Text("OpenWorkbooks.BranchChanged"), true);
            return false;
        }
    }
}
