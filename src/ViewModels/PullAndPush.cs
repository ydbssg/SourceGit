using System;
using System.Threading;
using System.Threading.Tasks;

namespace SourceGit.ViewModels
{
    public class PullAndPush : Popup
    {
        public Pull PullOptions { get; }
        public Push PushOptions { get; }

        public PullAndPush(Repository repo)
        {
            _repo = repo;
            PullOptions = new Pull(repo, null);
            PushOptions = new Push(repo, PullOptions.Current);
            CanTerminate = true;
        }

        public override async Task<bool> Sure()
        {
            if (!PullOptions.Check() || !PushOptions.Check())
                return false;

            using var cancellation = new CancellationTokenSource();
            _cancellation = cancellation;
            var token = cancellation.Token;
            try
            {
                if (!await CheckCurrentBranchAsync(token))
                    return true;

                ProgressDescription = App.Text("Operation.Pull");
                var pull = await PullOptions.ExecuteAsync(this, token);
                if (!pull.CanPush)
                    return pull.ClosePopup;

                if (await CheckCurrentBranchAsync(token))
                    await PushOptions.ExecuteAsync(this, token);

                // The pull has finished. A rejected push can be retried from the Push dialog.
                return true;
            }
            finally
            {
                _cancellation = null;
            }
        }

        public override void Terminate()
        {
            var _ = _cancellation?.CancelAsync();
        }

        private async Task<bool> CheckCurrentBranchAsync(CancellationToken token)
        {
            var current = await new Commands.QueryCurrentBranch(_repo.FullPath).GetResultAsync();
            if (token.IsCancellationRequested)
                return false;

            if (string.Equals(current, PullOptions.Current.Name, StringComparison.Ordinal) &&
                _repo.InProgressContext == null && !SpreadsheetPullConflict.HasPendingOperation(_repo))
                return true;

            _repo.SendNotification(App.Text("PullPush.BranchChanged"), true);
            return false;
        }

        private readonly Repository _repo;
        private CancellationTokenSource _cancellation = null;
    }
}
