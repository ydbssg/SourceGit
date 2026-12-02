using System;
using System.Collections.Generic;
using System.Threading.Tasks;

namespace SourceGit.Commands
{
    public class QueryRefsContainsCommit : Command
    {
        public QueryRefsContainsCommit(string repo, string commit, bool branchesOnly = false)
        {
            WorkingDirectory = repo;
            RaiseError = false;
            var scope = branchesOnly ? " refs/heads refs/remotes" : string.Empty;
            Args = $"for-each-ref --format=\"%(refname)%09%(symref)\" --contains {commit}{scope}";
        }

        public async Task<List<Models.Decorator>> GetResultAsync()
        {
            var outs = new List<Models.Decorator>();
            var rs = await ReadToEndAsync().ConfigureAwait(false);
            if (!rs.IsSuccess)
                return outs;

            var lines = rs.StdOut.Split(['\r', '\n'], StringSplitOptions.RemoveEmptyEntries);
            foreach (var line in lines)
            {
                var separator = line.IndexOf('\t');
                if (separator < 0 || separator != line.Length - 1)
                    continue;

                var name = line[..separator];
                if (name.StartsWith("refs/heads/", StringComparison.Ordinal))
                    outs.Add(new() { Name = name.Substring("refs/heads/".Length), Type = Models.DecoratorType.LocalBranchHead });
                else if (name.StartsWith("refs/remotes/", StringComparison.Ordinal))
                    outs.Add(new() { Name = name.Substring("refs/remotes/".Length), Type = Models.DecoratorType.RemoteBranchHead });
                else if (name.StartsWith("refs/tags/", StringComparison.Ordinal))
                    outs.Add(new() { Name = name.Substring("refs/tags/".Length), Type = Models.DecoratorType.Tag });
            }

            return outs;
        }
    }
}
