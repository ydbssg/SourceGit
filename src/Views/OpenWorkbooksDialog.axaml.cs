using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading.Tasks;
using Avalonia.Interactivity;

namespace SourceGit.Views
{
    public partial class OpenWorkbooksDialog : ChromelessWindow
    {
        public OpenWorkbooksDialog()
        {
            InitializeComponent();
        }

        internal OpenWorkbooksDialog(Dictionary<string, string> workbooks, Func<IReadOnlySet<string>, Task<HashSet<string>>> closeWorkbooks)
            : this()
        {
            _workbooks = workbooks;
            _closeWorkbooks = closeWorkbooks;
            RefreshList();
        }

        private void RefreshList()
        {
            WorkbookPaths.Text = string.Join(Environment.NewLine, _workbooks.Values.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            WorkbookList.IsVisible = _workbooks.Count > 0;
            CloseWorkbooksButton.IsEnabled = _workbooks.Count > 0;
        }

        private async void CloseWorkbooks(object sender, RoutedEventArgs e)
        {
            Buttons.IsEnabled = false;
            Closing += PreventCloseWhileWorking;
            Message.Text = App.Text("OpenWorkbooks.Closing");
            try
            {
                var stillOpen = await _closeWorkbooks(_workbooks.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase));
                foreach (var path in _workbooks.Keys.ToArray())
                {
                    if (!stillOpen.Contains(path))
                        _workbooks.Remove(path);
                }

                Message.Text = App.Text(_workbooks.Count == 0 ? "OpenWorkbooks.Closed" : "OpenWorkbooks.StillOpen");
                RefreshList();
            }
            catch (Exception ex)
            {
                Native.OS.LogException(ex);
                Message.Text = App.Text("OpenWorkbooks.StillOpen");
            }
            finally
            {
                Closing -= PreventCloseWhileWorking;
                Buttons.IsEnabled = true;
            }
        }

        private void PreventCloseWhileWorking(object sender, Avalonia.Controls.WindowClosingEventArgs e)
        {
            e.Cancel = true;
        }

        private void Continue(object sender, RoutedEventArgs e) => Close(true);
        private void Cancel(object sender, RoutedEventArgs e) => Close(false);

        private readonly Dictionary<string, string> _workbooks;
        private readonly Func<IReadOnlySet<string>, Task<HashSet<string>>> _closeWorkbooks;
    }
}
