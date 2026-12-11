using System;
using System.Collections.Generic;
using System.IO;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;
using System.Runtime.InteropServices.Marshalling;
using System.Runtime.Versioning;
using System.Threading.Tasks;

namespace SourceGit.Native
{
    [SupportedOSPlatform("windows")]
    internal static unsafe class ExcelWorkbooks
    {
        public static Task<HashSet<string>> FindAsync()
        {
            return Task.Run(() => VisitWorkbooks(null));
        }

        public static Task<HashSet<string>> CloseAsync(IReadOnlySet<string> paths)
        {
            return Task.Run(() =>
            {
                VisitWorkbooks(paths);
                return VisitWorkbooks(null);
            });
        }

        private static HashSet<string> VisitWorkbooks(IReadOnlySet<string> pathsToClose)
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
                        VisitCollection(application, "Workbooks", false, window, paths, pathsToClose);
                        VisitCollection(application, "ProtectedViewWindows", true, window, paths, pathsToClose);
                        return false;
                    }, 0);
                    return true;
                }, 0);
            }
            finally
            {
                CoUninitialize();
            }

            return paths;
        }

        private static void VisitCollection(ComVariant application, string name, bool protectedView, nint window,
            HashSet<string> paths, IReadOnlySet<string> pathsToClose)
        {
            using var collection = Read(application, name);
            using var count = Read(collection, "Count");
            if (count.VarType != VarEnum.VT_I4)
                return;

            // Close removes items from the collection.
            for (var index = count.As<int>(); index > 0; index--)
            {
                using var item = Read(collection, "Item", index);
                using var protectedWorkbook = protectedView ? Read(item, "Workbook") : default;
                var workbook = protectedView ? protectedWorkbook : item;
                using var fullName = Read(workbook, "FullName");
                if (fullName.VarType != VarEnum.VT_BSTR ||
                    fullName.As<string>() is not { } file || !Path.IsPathFullyQualified(file))
                    continue;

                var path = Path.GetFullPath(file);
                paths.Add(path);
                if (pathsToClose?.Contains(path) != true)
                    continue;

                if (!protectedView)
                {
                    using var alerts = Read(application, "DisplayAlerts");
                    if (alerts.VarType != VarEnum.VT_BOOL || !alerts.As<bool>())
                        continue;

                    using var saved = Read(workbook, "Saved");
                    if (saved.VarType != VarEnum.VT_BOOL || !saved.As<bool>())
                        SetForegroundWindow(window);
                }

                // Leaving SaveChanges unspecified lets Excel prompt the user for unsaved changes.
                using var closed = Invoke(item, "Close", Method);
            }
        }

        private static ComVariant Read(ComVariant instance, string name, int? index = null)
        {
            return Invoke(instance, name, index.HasValue ? (ushort)(PropertyGet | Method) : PropertyGet, index);
        }

        private static ComVariant Invoke(ComVariant instance, string name, ushort flags, int? index = null)
        {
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
                if (getId(dispatch, &iidNull, &names, 1, userLocale, &id) < 0)
                    return default;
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
            if (invoke(dispatch, id, &iidNull, userLocale, flags, &args, &result, 0, 0) >= 0)
                return result;

            result.Dispose();
            return default;
        }

        private static bool HasClass(nint window, ReadOnlySpan<char> name)
        {
            Span<char> buffer = stackalloc char[16];
            fixed (char* text = buffer)
            {
                var length = GetClassName(window, text, buffer.Length);
                return length == name.Length && buffer[..length].SequenceEqual(name);
            }
        }

        private const ushort Method = 1;
        private const ushort PropertyGet = 2;
        private delegate bool EnumWindowProc(nint window, nint parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumWindows(EnumWindowProc callback, nint parameter);

        [DllImport("user32.dll")]
        private static extern bool EnumChildWindows(nint parent, EnumWindowProc callback, nint parameter);

        [DllImport("user32.dll", CharSet = CharSet.Unicode)]
        private static extern int GetClassName(nint window, char* className, int maxCount);

        [DllImport("user32.dll")]
        private static extern uint GetWindowThreadProcessId(nint window, out uint processId);

        [DllImport("user32.dll")]
        private static extern bool SetForegroundWindow(nint window);

        [DllImport("oleacc.dll")]
        private static extern int AccessibleObjectFromWindow(nint window, uint objectId, in Guid iid, out nint dispatch);

        [DllImport("ole32.dll")]
        private static extern int CoInitializeEx(nint reserved, uint apartment);

        [DllImport("ole32.dll")]
        private static extern void CoUninitialize();
    }
}
