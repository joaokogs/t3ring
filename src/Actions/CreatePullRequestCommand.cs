namespace Loupedeck.T3RingsPlugin
{
    using System.Threading;
    using System.Threading.Tasks;

    // Creates the pull request for the open thread's branch, as T3 Code's Create PR does.
    public class CreatePullRequestCommand : T3Command
    {
        public CreatePullRequestCommand()
            : base("Create PR", "Creates the pull request for the branch of the thread open in T3 Code. Hold on a keypad to confirm.", Faces.PullRequest, requiresHold: true)
        {
        }

        protected override Task<String> ExecuteAsync(T3Settings settings, CancellationToken ct) => T3Actions.GitAsync(settings, T3Actions.PullRequestAction, ct);
    }
}
