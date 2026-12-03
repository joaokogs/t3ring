namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Diagnostics;
    using System.Text.Json.Nodes;
    using System.Threading;
    using System.Threading.Tasks;

    // The actions themselves, over one T3Client session each. Everything user-facing here is a plain
    // sentence: the action face shows it, and the plugin log keeps it for support.
    public static class T3Actions
    {
        public const String CommitAction = "commit";
        public const String PushAction = "push";
        public const String PullRequestAction = "create_pr";

        // Runs one of T3 Code's stacked git actions on the open thread's checkout. The status check is
        // T3 Code's own menu logic, so a press that can't work says why instead of failing mid-action.
        public static async Task<String> GitAsync(T3Settings settings, String action, CancellationToken ct)
        {
            await using var client = await T3Client.ConnectAsync(settings, ct).ConfigureAwait(false);
            var shell = T3Shell.Parse(await client.ReadShellSnapshotAsync(ct).ConfigureAwait(false));
            var thread = shell.Selected() ?? throw new T3Exception("Open a thread in T3 Code first.");
            var project = shell.ProjectOf(thread.ProjectId) ?? throw new T3Exception("The thread's project isn't in T3 Code's list.");
            var cwd = String.IsNullOrWhiteSpace(thread.WorktreePath) ? project.WorkspaceRoot : thread.WorktreePath;

            var status = await client.RequestAsync("vcs.refreshStatus", new JsonObject { ["cwd"] = cwd }, ct).ConfigureAwait(false);
            EnsureCanRun(status, action);

            String toast = null;
            String failure = null;
            await client.StreamAsync("git.runStackedAction", new JsonObject
            {
                ["actionId"] = Guid.NewGuid().ToString(),
                ["cwd"] = cwd,
                ["action"] = action,
                ["threadId"] = thread.Id,
            }, value =>
            {
                switch (value?["kind"]?.GetValue<String>())
                {
                    case "action_finished":
                        toast = value["result"]?["toast"]?["title"]?.GetValue<String>() ?? FinishedLabel(action);
                        break;
                    case "action_failed":
                        failure = value["message"]?.GetValue<String>();
                        break;
                }
            }, ct).ConfigureAwait(false);

            if (failure != null)
            {
                throw new T3Exception(failure);
            }

            return toast ?? FinishedLabel(action);
        }

        // ---------- preflight ----------

        private static void EnsureCanRun(JsonNode status, String action)
        {
            if (status == null)
            {
                throw new T3Exception("T3 Code didn't return the checkout status.");
            }

            if (status["isRepo"]?.GetValue<Boolean>() != true)
            {
                throw new T3Exception("The open thread isn't in a git repository.");
            }

            var branch = status["refName"]?.GetValue<String>();
            var hasChanges = status["hasWorkingTreeChanges"]?.GetValue<Boolean>() == true;
            var hasOpenPr = status["pr"]?["state"]?.GetValue<String>() == "open";
            var isAhead = status["aheadCount"]?.GetValue<Int32>() > 0;
            var isBehind = status["behindCount"]?.GetValue<Int32>() > 0;
            var reachable = status["hasUpstream"]?.GetValue<Boolean>() == true || status["hasPrimaryRemote"]?.GetValue<Boolean>() == true;

            if (action == CommitAction)
            {
                if (!hasChanges)
                {
                    throw new T3Exception("Nothing to commit: the worktree is clean.");
                }

                return;
            }

            if (String.IsNullOrWhiteSpace(branch))
            {
                throw new T3Exception("Detached HEAD: check out a branch before pushing.");
            }

            if (action == PushAction && hasChanges)
            {
                throw new T3Exception("Commit the local changes before pushing.");
            }

            if (action == PullRequestAction && hasChanges)
            {
                throw new T3Exception("Commit the local changes before creating a pull request.");
            }

            if (isBehind)
            {
                throw new T3Exception("The branch is behind its remote. Pull or rebase first.");
            }

            if (!reachable)
            {
                throw new T3Exception("Add an origin remote before pushing or creating a pull request.");
            }

            if (action == PushAction && !isAhead)
            {
                throw new T3Exception("No local commits to push.");
            }

            if (action == PullRequestAction)
            {
                if (hasOpenPr)
                {
                    throw new T3Exception("This branch already has an open pull request.");
                }

                if (status["isDefaultRef"]?.GetValue<Boolean>() == true)
                {
                    throw new T3Exception($"Check out a feature branch first: {branch} is the default branch.");
                }

                if ((status["aheadOfDefaultCount"]?.GetValue<Int32>() ?? status["aheadCount"]?.GetValue<Int32>() ?? 0) <= 0)
                {
                    throw new T3Exception("No commits ahead of the default branch yet.");
                }
            }
        }

        private static String FinishedLabel(String action) => action switch
        {
            CommitAction => "Committed",
            PushAction => "Pushed",
            PullRequestAction => "Pull request created",
            _ => "Done",
        };

        // ---------- OS hand-offs ----------

        public static void OpenUrl(String url)
        {
            var info = new ProcessStartInfo
            {
                UseShellExecute = false,
                CreateNoWindow = true,
                FileName = OperatingSystem.IsWindows() ? "rundll32" : OperatingSystem.IsMacOS() ? "open" : "xdg-open",
            };

            if (OperatingSystem.IsWindows())
            {
                info.ArgumentList.Add("url.dll,FileProtocolHandler");
            }

            info.ArgumentList.Add(url);
            Process.Start(info);
        }
    }
}

