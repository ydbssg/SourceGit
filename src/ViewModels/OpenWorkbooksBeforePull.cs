using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;
using Avalonia.Controls.ApplicationLifetimes;

namespace SourceGit.ViewModels
{
    internal static class OpenWorkbooksBeforePull
    {
        public static Task<bool> ConfirmAsync(Repository repo, Models.Branch branch, CancellationToken token)
        {
            if (!OperatingSystem.IsWindows())
            {
                return Task.FromResult(true);
            }

            return ConfirmWindowsAsync(repo, branch, token);
        }

        [SupportedOSPlatform("windows")]
        private static async Task<bool> ConfirmWindowsAsync(Repository repo, Models.Branch branch, CancellationToken token)
        {
            Dictionary<string, string> workbooks;
            try
            {
                workbooks = await CheckAsync(repo.FullPath, null, token);
            }
            catch (OperationCanceledException) when (token.IsCancellationRequested)
            {
                return false;
            }
            catch (Exception e) when (e is IOException or UnauthorizedAccessException or System.ComponentModel.Win32Exception)
            {
                repo.SendNotification(App.Text("OpenWorkbooks.CheckFailed", e.Message), true);
                return false;
            }

            if (token.IsCancellationRequested)
            {
                return false;
            }

            if (workbooks.Count == 0)
            {
                return true;
            }

            if (App.Current?.ApplicationLifetime is not IClassicDesktopStyleApplicationLifetime { MainWindow: { } owner })
            {
                return false;
            }

            var dialog = new Views.OpenWorkbooksDialog(workbooks, paths => CheckAsync(repo.FullPath, paths, token));
            var confirmed = await dialog.ShowDialog<bool>(owner);
            if (!confirmed || token.IsCancellationRequested)
            {
                return false;
            }

            var current = await new Commands.QueryCurrentBranch(repo.FullPath).GetResultAsync();
            if (token.IsCancellationRequested)
            {
                return false;
            }

            if (string.Equals(current, branch.IsDetachedHead ? string.Empty : branch.Name, StringComparison.Ordinal))
            {
                return true;
            }

            repo.SendNotification(App.Text("OpenWorkbooks.BranchChanged"), true);
            return false;
        }

        [SupportedOSPlatform("windows")]
        private static async Task<Dictionary<string, string>> CheckAsync(string repo, IReadOnlySet<string> pathsToClose, CancellationToken token)
        {
            token.ThrowIfCancellationRequested();
            HashSet<string> openPaths;
            if (pathsToClose == null)
            {
                openPaths = await Native.ExcelWorkbooks.FindAsync().ConfigureAwait(false);
            }
            else
            {
                // Only the explicit Close action may ask the editor to close the listed files.
                openPaths = await Native.ExcelWorkbooks.CloseAsync(pathsToClose, token).ConfigureAwait(false);
            }

            var otherOpenPaths = new List<string>();
            foreach (var path in openPaths)
            {
                if (IsWorkbookPath(path))
                {
                    continue;
                }

                var relative = Path.GetRelativePath(repo, path).Replace('\\', '/');
                if (!Path.IsPathRooted(relative) && relative != "." && relative != ".." && !relative.StartsWith("../", StringComparison.Ordinal))
                {
                    otherOpenPaths.Add(relative);
                }
            }

            // Run the same check after Close and Recheck. A missing COM result does not
            // mean that WPS released the workbook, and another workbook may have opened.
            var tracked = await Commands.ReadRepositoryFile.ReadTrackedWorkbookPathsAsync(repo, otherOpenPaths, token).ConfigureAwait(false);
            var workbooks = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var relative in tracked)
            {
                token.ThrowIfCancellationRequested();
                var path = Path.GetFullPath(relative, repo);
                if (openPaths.Contains(path) || (IsWorkbookPath(path) && Native.ExcelWorkbooks.IsInUse(path)))
                {
                    workbooks.TryAdd(path, relative);
                }
            }

            return workbooks;
        }

        private static bool IsWorkbookPath(string path)
        {
            return Path.GetExtension(path).ToLowerInvariant() is ".xls" or ".xlsx" or ".xlsm" or ".xlsb" or ".et" or ".ods";
        }
    }
}
