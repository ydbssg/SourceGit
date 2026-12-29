using System;
using System.IO;

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Platform.Storage;

namespace SourceGit.Views
{
    public partial class SubmoduleRevisionCompare : ChromelessWindow
    {
        public SubmoduleRevisionCompare()
        {
            InitializeComponent();
        }

        private void OnChangeContextRequested(object sender, ContextRequestedEventArgs e)
        {
            if (DataContext is ViewModels.SubmoduleRevisionCompare { ChangeSelection: { Count: > 0 } selection } vm)
            {
                var patch = new MenuItem();
                patch.Header = App.Text("FileCM.SaveAsPatch");
                patch.Icon = this.CreateMenuIcon("Icons.Save");
                patch.Click += async (_, e) =>
                {
                    var storageProvider = this.StorageProvider;
                    if (storageProvider == null)
                        return;

                    var options = new FilePickerSaveOptions();
                    options.Title = App.Text("FileCM.SaveAsPatch");
                    options.DefaultExtension = ".patch";
                    options.FileTypeChoices = [new FilePickerFileType("Patch File") { Patterns = ["*.patch"] }];

                    try
                    {
                        var storageFile = await storageProvider.SaveFilePickerAsync(options);
                        if (storageFile != null)
                        {
                            var saveTo = storageFile.Path.LocalPath;
                            var succ = await vm.SaveChangesAsPatchAsync(selection.Changes, saveTo);
                            if (succ)
                                await new Alert().ShowAsync(this, "Save patch successfully.", false);
                        }
                    }
                    catch (Exception exception)
                    {
                        await new Alert().ShowAsync(this, $"Failed to save as patch: {exception.Message}", true);
                    }

                    e.Handled = true;
                };

                var selectedSingleFolder = selection.IsSingleFolder;
                var fullPathOfFolder = selectedSingleFolder ? vm.GetAbsPath(selection.SingleFolderPath) : null;

                var menu = new ContextMenu();
                if (selection.Count == 1)
                {
                    var change = selection.Changes[0];
                    var changeFullPath = vm.GetAbsPath(change.Path);

                    if (!selection.HasFolder)
                    {
                        var openWithMerger = new MenuItem();
                        openWithMerger.Header = App.Text("OpenInExternalMergeTool");
                        openWithMerger.Icon = this.CreateMenuIcon("Icons.OpenWith");
                        openWithMerger.Tag = OperatingSystem.IsMacOS() ? "⌘+⇧+D" : "Ctrl+Shift+D";
                        openWithMerger.Click += (_, ev) =>
                        {
                            vm.OpenInExternalDiffTool(change);
                            ev.Handled = true;
                        };
                        menu.Items.Add(openWithMerger);
                    }

                    if (!selection.HasFolder || selectedSingleFolder)
                    {
                        var explore = new MenuItem();
                        explore.Header = App.Text("RevealFile");
                        explore.Icon = this.CreateMenuIcon("Icons.Explore");
                        explore.IsEnabled = selectedSingleFolder ? Directory.Exists(fullPathOfFolder) : File.Exists(changeFullPath);
                        explore.Click += (_, ev) =>
                        {
                            Native.OS.OpenInFileManager(selectedSingleFolder ? fullPathOfFolder : changeFullPath);
                            ev.Handled = true;
                        };
                        menu.Items.Add(explore);
                    }

                    if (menu.Items.Count > 0)
                        menu.Items.Add(new MenuItem() { Header = "-" });

                    menu.Items.Add(patch);
                }
                else
                {
                    if (selectedSingleFolder)
                    {
                        var explore = new MenuItem();
                        explore.Header = App.Text("RevealFile");
                        explore.Icon = this.CreateMenuIcon("Icons.Explore");
                        explore.IsEnabled = Directory.Exists(fullPathOfFolder);
                        explore.Click += (_, ev) =>
                        {
                            Native.OS.OpenInFileManager(fullPathOfFolder);
                            ev.Handled = true;
                        };

                        menu.Items.Add(explore);
                        menu.Items.Add(new MenuItem() { Header = "-" });
                    }

                    menu.Items.Add(patch);
                }

                menu.Items.Add(new MenuItem() { Header = "-" });
                var fileCopy = new FilePathCopy(selection, vm.GetAbsPath);
                fileCopy.AddMenuItems(this, menu);
                menu.Open(sender as Control);
            }

            e.Handled = true;
        }

        private async void OnChangeCollectionViewKeyDown(object sender, KeyEventArgs e)
        {
            if (DataContext is not ViewModels.SubmoduleRevisionCompare { ChangeSelection: { Count: > 0 } selection } vm)
                return;

            var cmdKey = OperatingSystem.IsMacOS() ? KeyModifiers.Meta : KeyModifiers.Control;
            if (FilePathCopy.GetShortcut(e) is { } format)
            {
                var fileCopy = new FilePathCopy(selection, vm.GetAbsPath);
                await this.CopyTextAsync(fileCopy.GetText(format));
                e.Handled = true;
            }
            else if (e.Key == Key.F && e.KeyModifiers == cmdKey)
            {
                ChangeSearchBox.Focus();
                e.Handled = true;
            }
        }
    }
}
