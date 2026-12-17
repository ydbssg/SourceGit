using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.Native
{
    [SupportedOSPlatform("windows")]
    internal static class ExcelWorkbooks
    {
        public static Task<HashSet<string>> FindAsync()
        {
            return Task.Run(() => VisitWorkbooks(null));
        }

        public static Task<HashSet<string>> CloseAsync(IReadOnlySet<string> paths, CancellationToken token = default)
        {
            return Task.Run(async () =>
            {
                // Only retry unresolved paths. Once Close reaches an editor, even a
                // cancelled save prompt must not be followed by a second Close.
                var pending = new HashSet<string>(paths, StringComparer.OrdinalIgnoreCase);
                int[] delays = [0, 150, 300, 500, 800];
                HashSet<string> open = null;
                foreach (var delay in delays)
                {
                    await Task.Delay(delay, token).ConfigureAwait(false);
                    if (pending.Count > 0)
                    {
                        VisitWorkbooks(pending, token);
                    }

                    // WPS may release its file handle after removing the workbook from COM.
                    // Poll the handle without sending another Close to that workbook.
                    open = VisitWorkbooks(null);
                    var waiting = false;
                    foreach (var path in paths)
                    {
                        if (open.Contains(path))
                        {
                            if (pending.Contains(path))
                            {
                                waiting = true;
                            }
                        }
                        else if (IsInUse(path))
                        {
                            waiting = true;
                        }
                        else
                        {
                            pending.Remove(path);
                        }
                    }

                    if (!waiting)
                    {
                        break;
                    }
                }

                return open;
            }, token);
        }

        public static bool IsInUse(string path)
        {
            // Busy WPS instances can reject the FullName COM query. Check the workbook
            // itself without writing to it. A leftover ~$ file alone is not a live lock.
            try
            {
                using var handle = File.OpenHandle(path, FileMode.Open, FileAccess.Read, FileShare.None);
                return false;
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                // ERROR_SHARING_VIOLATION or ERROR_LOCK_VIOLATION.
                return true;
            }
            catch (FileNotFoundException)
            {
                return false;
            }
            catch (DirectoryNotFoundException)
            {
                // A tracked path can be absent in a sparse checkout or deleted locally.
                return false;
            }
        }

        private static HashSet<string> VisitWorkbooks(HashSet<string> pathsToClose, CancellationToken token = default)
        {
            var paths = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (CoInitializeEx(0, 0) < 0)
                return paths;

            try
            {
                var visited = new HashSet<uint>();
                EnumWindows((window, _) =>
                {
                    if (!HasClass(window, "XLMAIN"))
                        return true;

                    GetWindowThreadProcessId(window, out var process);
                    if (visited.Contains(process))
                        return true;

                    EnumChildWindows(window, (child, _) =>
                    {
                        if (!HasClass(child, "EXCEL7"))
                            return true;

                        var iid = new Guid("00020400-0000-0000-C000-000000000046");
                        if (AccessibleObjectFromWindow(child, 0xFFFFFFF0, in iid, out var dispatch) < 0 || dispatch == 0)
                            return true;

                        using var document = ComVariant.CreateRaw(VarEnum.VT_DISPATCH, dispatch);
                        using var application = Read(document, "Application");
                        if (application.VarType != VarEnum.VT_DISPATCH)
                            return true;

                        visited.Add(process);
                        VisitCollection(application, "Workbooks", false, window, paths, pathsToClose, token);
                        VisitCollection(application, "ProtectedViewWindows", true, window, paths, pathsToClose, token);
                        return false;
                    }, 0);
                    return true;
                }, 0);

                // WPS can keep the workbook locked while its Excel-compatible window
                // is unavailable. Only attach to a running instance, never start WPS.
                if (pathsToClose is { Count: > 0 } && !token.IsCancellationRequested)
                {
                    VisitRunningWps(paths, pathsToClose, token);
                }
            }
            finally
            {
                CoUninitialize();
            }

            return paths;
        }

        private static void VisitRunningWps(HashSet<string> paths, HashSet<string> pathsToClose, CancellationToken token)
        {
            // KET.Application exposes IUnknown through the Running Object Table.
            var clsid = new Guid("45540001-5750-5300-4B49-4E47534F4655");
            var status = GetActiveObject(in clsid, 0, out var active);
            if (status < 0 || active == 0)
            {
                return;
            }

            try
            {
                var iid = new Guid("00020400-0000-0000-C000-000000000046");
                status = Marshal.QueryInterface(active, in iid, out var dispatch);
                if (status < 0 || dispatch == 0)
                {
                    return;
                }

                using var application = ComVariant.CreateRaw(VarEnum.VT_DISPATCH, dispatch);
                using var hwnd = Read(application, "Hwnd");
                var window = hwnd.VarType == VarEnum.VT_I4 ? (nint)hwnd.As<int>() : 0;
                VisitCollection(application, "Workbooks", false, window, paths, pathsToClose, token);
            }
            finally
            {
                Marshal.Release(active);
            }
        }

        private static void VisitCollection(ComVariant application, string name, bool protectedView, nint window,
            HashSet<string> paths, HashSet<string> pathsToClose, CancellationToken token)
        {
            using var collection = Read(application, name);
            using var count = Read(collection, "Count");
            if (count.VarType != VarEnum.VT_I4)
                return;

            // Close removes items from the collection.
            for (var index = count.As<int>(); index > 0; index--)
            {
                if (token.IsCancellationRequested || pathsToClose is { Count: 0 })
                {
                    return;
                }

                using var item = Read(collection, "Item", index);
                using var protectedWorkbook = protectedView ? Read(item, "Workbook") : default;
                var workbook = protectedView ? protectedWorkbook : item;
                var path = GetWorkbookPath(workbook);
                if (path == null)
                {
                    continue;
                }

                paths.Add(path);
                if (pathsToClose?.Contains(path) != true)
                {
                    continue;
                }

                if (!protectedView)
                {
                    using var alerts = Read(application, "DisplayAlerts");
                    if (alerts.VarType != VarEnum.VT_BOOL)
                    {
                        continue;
                    }
                    if (!alerts.As<bool>())
                    {
                        pathsToClose.Remove(path);
                        continue;
                    }

                    using var saved = Read(workbook, "Saved");
                    if (saved.VarType != VarEnum.VT_BOOL)
                    {
                        continue;
                    }
                    if (!saved.As<bool>() && window != 0)
                    {
                        SetForegroundWindow(window);
                    }
                }

                if (token.IsCancellationRequested)
                {
                    return;
                }

                // Omit SaveChanges to preserve the editor's save prompt. A COM call
                // rejected before dispatch is safe to retry. Other results are final.
                using var closed = Invoke(item, "Close", Method, null, out var status);
                if (status != RpcRetryLater && status != RpcCallRejected)
                {
                    pathsToClose.Remove(path);
                }
            }
        }

        private static string GetWorkbookPath(ComVariant workbook)
        {
            using var fullName = Read(workbook, "FullName");
            if (fullName.VarType == VarEnum.VT_BSTR && fullName.As<string>() is { } file && Path.IsPathFullyQualified(file))
            {
                return Path.GetFullPath(file);
            }

            // Some WPS versions reject FullName while still exposing Path and Name.
            // Never match by the filename alone across different checkouts.
            using var folder = Read(workbook, "Path");
            using var name = Read(workbook, "Name");
            if (folder.VarType != VarEnum.VT_BSTR || name.VarType != VarEnum.VT_BSTR ||
                folder.As<string>() is not { } directory || !Path.IsPathFullyQualified(directory) ||
                name.As<string>() is not { Length: > 0 } leaf || Path.GetFileName(leaf) != leaf)
            {
                return null;
            }

            return Path.GetFullPath(Path.Combine(directory, leaf));
        }

        private static ComVariant Read(ComVariant instance, string name, int? index = null)
        {
            return Invoke(instance, name, index.HasValue ? (ushort)(PropertyGet | Method) : PropertyGet, index, out _);
        }

        private static unsafe ComVariant Invoke(ComVariant instance, string name, ushort flags, int? index, out int status)
        {
            status = unchecked((int)0x80004002); // E_NOINTERFACE
            if (instance.VarType != VarEnum.VT_DISPATCH)
                return default;

            var dispatch = instance.GetRawDataRef<nint>();
            if (dispatch == 0)
                return default;

            // Use IDispatch directly so this also works in Native AOT releases.
            var vtable = *(nint**)dispatch;
            var getId = (delegate* unmanaged[Stdcall]<nint, Guid*, char**, uint, uint, int*, int>)vtable[5];
            var invoke = (delegate* unmanaged[Stdcall]<nint, int, Guid*, uint, ushort, DISPPARAMS*, ComVariant*, nint, nint, int>)vtable[6];
            var iidNull = Guid.Empty;
            const uint userLocale = 0x0400;
            int id;
            fixed (char* member = name)
            {
                var names = member;
                status = getId(dispatch, &iidNull, &names, 1, userLocale, &id);
                if (status < 0)
                {
                    return default;
                }
            }

            var args = new DISPPARAMS();
            var argument = default(ComVariant);
            if (index.HasValue)
            {
                argument = ComVariant.Create(index.Value);
                args.rgvarg = (nint)(&argument);
                args.cArgs = 1;
            }

            var result = default(ComVariant);
            status = invoke(dispatch, id, &iidNull, userLocale, flags, &args, &result, 0, 0);
            if (status >= 0)
            {
                return result;
            }

            result.Dispose();
            return default;
        }

        private static unsafe bool HasClass(nint window, ReadOnlySpan<char> name)
        {
            Span<char> buffer = stackalloc char[16];
            fixed (char* text = buffer)
            {
                var length = GetClassName(window, text, buffer.Length);
                return length == name.Length && buffer[..length].SequenceEqual(name);
            }
        }

        private const int RpcRetryLater = unchecked((int)0x8001010A);
        private const int RpcCallRejected = unchecked((int)0x80010001);
        private const ushort Method = 1;
        private const ushort PropertyGet = 2;
        private delegate bool EnumWindowProc(nint window, nint parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowProc callback, nint parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(nint parent, EnumWindowProc callback, nint parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern unsafe int GetClassName(nint window, char* className, int maxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(nint window);

        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(nint window, uint objectId, in Guid iid, out nint dispatch);

        [DllImport("oleaut32.dll")]
        private static extern int GetActiveObject(in Guid clsid, nint reserved, out nint active);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(nint reserved, uint apartment);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();
    }
}
