using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

using Avalonia.Controls;
using Avalonia.Input;

namespace SourceGit.Views
{
    internal sealed class FilePathCopy
    {
        public enum Format
        {
            Name,
            RelativePath,
            FullPath,
        }

        public FilePathCopy(string path, Func<string, string> getAbsPath, bool isFolder = false)
        {
            _path = path;
            _getAbsPath = getAbsPath;
            _isFolder = isFolder;
        }

        public FilePathCopy(ViewModels.ChangeSelection selection, Func<string, string> getAbsPath)
        {
            _getAbsPath = getAbsPath;

            // A single selected folder also contains all its changes. Copy the folder itself.
            if (selection.IsSingleFolder)
            {
                _path = selection.SingleFolderPath;
                _isFolder = true;
            }
            else if (selection.Count == 1)
            {
                _path = selection.Changes[0].Path;
            }
            else
            {
                _changes = selection.Changes;
            }
        }

        public static Format? GetShortcut(KeyEventArgs e)
        {
            if (e.Key != Key.C)
            {
                return null;
            }

            var cmdKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (e.KeyModifiers == cmdKey)
            {
                return Format.Name;
            }

            if (e.KeyModifiers == (cmdKey | KeyModifiers.Alt))
            {
                return Format.RelativePath;
            }

            if (e.KeyModifiers == (cmdKey | KeyModifiers.Shift))
            {
                return Format.FullPath;
            }

            return null;
        }

        public void AddMenuItems(Control owner, ContextMenu menu)
        {
            var isMac = OperatingSystem.IsMacOS();
            var nameKey = _isFolder ? "CopyFolderName" : "CopyFileName";
            AddItem(nameKey, isMac ? "⌘+C" : "Ctrl+C", Format.Name);
            AddItem("CopyPath", isMac ? "⌘+⌥+C" : "Ctrl+Alt+C", Format.RelativePath);
            AddItem("CopyFullPath", isMac ? "⌘+⇧+C" : "Ctrl+Shift+C", Format.FullPath);

            void AddItem(string key, string shortcut, Format format)
            {
                var item = new MenuItem();
                item.Header = App.Text(key);
                item.Icon = owner.CreateMenuIcon("Icons.Copy");
                item.Tag = shortcut;
                item.Click += async (_, e) =>
                {
                    await owner.CopyTextAsync(GetText(format));
                    e.Handled = true;
                };

                menu.Items.Add(item);
            }
        }

        public string GetText(Format format)
        {
            if (_changes == null)
            {
                return FormatPath(_path, format);
            }

            var builder = new StringBuilder();
            foreach (var change in _changes)
            {
                builder.AppendLine(FormatPath(change.Path, format));
            }

            return builder.ToString();
        }

        private string FormatPath(string path, Format format)
        {
            if (format == Format.FullPath)
            {
                return _getAbsPath(path);
            }

            if (format == Format.RelativePath)
            {
                return path;
            }

            // Strip only the last extension. Keep dotfiles like .gitignore and dotted folder names intact.
            var name = Path.GetFileName(path);
            var dot = name.LastIndexOf('.');
            if (!_isFolder && dot > 0 && dot < name.Length - 1)
            {
                return name[..dot];
            }

            return name;
        }

        private readonly string _path;
        private readonly bool _isFolder;
        private readonly List<Models.Change> _changes;
        private readonly Func<string, string> _getAbsPath;
    }
}
