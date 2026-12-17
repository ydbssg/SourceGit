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

        internal OpenWorkbooksDialog(Dictionary<string, string> workbooks, Func<IReadOnlySet<string>, Task<Dictionary<string, string>>> checkWorkbooks)
            : this()
        {
            _workbooks = workbooks;
            _checkWorkbooks = checkWorkbooks;
            RefreshList();
        }

        private void RefreshList()
        {
            WorkbookPaths.Text = string.Join(Environment.NewLine, _workbooks.Values.OrderBy(path => path, StringComparer.OrdinalIgnoreCase));
            WorkbookList.IsVisible = _workbooks.Count > 0;
            CloseWorkbooksButton.IsEnabled = _workbooks.Count > 0;
            ContinueButton.Content = App.Text(_workbooks.Count == 0 ? "OpenWorkbooks.Continue" : "OpenWorkbooks.ContinueAnyway");
        }

        private async void CloseWorkbooks(object sender, RoutedEventArgs e)
        {
            var pathsToClose = _workbooks.Keys.ToHashSet(StringComparer.OrdinalIgnoreCase);
            await RefreshWorkbooksAsync(pathsToClose);
        }

        private async void Recheck(object sender, RoutedEventArgs e)
        {
            // Rechecking after a manual close must never close other open workbooks.
            await RefreshWorkbooksAsync(null);
        }

        private async Task RefreshWorkbooksAsync(IReadOnlySet<string> pathsToClose)
        {
            Buttons.IsEnabled = false;
            Closing += PreventCloseWhileWorking;
            Message.Text = App.Text(pathsToClose == null ? "OpenWorkbooks.Checking" : "OpenWorkbooks.Closing");
            try
            {
                _workbooks = await _checkWorkbooks(pathsToClose);
                Message.Text = App.Text(_workbooks.Count == 0 ? "OpenWorkbooks.Closed" : "OpenWorkbooks.StillOpen");
                RefreshList();
            }
            catch (Exception ex)
            {
                Native.OS.LogException(ex);
                Message.Text = App.Text("OpenWorkbooks.CheckFailed", ex.Message);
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

        private Dictionary<string, string> _workbooks;
        private readonly Func<IReadOnlySet<string>, Task<Dictionary<string, string>>> _checkWorkbooks;
    }
}
