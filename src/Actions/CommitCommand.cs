namespace Loupedeck.T3RingsPlugin
{
    using System.Threading;
    using System.Threading.Tasks;

    // Commits the open thread's changes; T3 Code writes the message unless one is configured.
    public class CommitCommand : T3Command
    {
        public CommitCommand()
            : base("Commit", "Commits the changes in the checkout of the thread open in T3 Code.", Faces.Commit, requiresHold: false)
        {
        }

        protected override Task<String> ExecuteAsync(T3Settings settings, CancellationToken ct) => T3Actions.GitAsync(settings, T3Actions.CommitAction, ct);
    }
}
