namespace Loupedeck.T3RingsPlugin
{
    using System.Threading;
    using System.Threading.Tasks;

    // Does what T3 Code's New thread button does: brings the app forward and opens its new-thread
    // draft (the project picker appears when several projects are open). Nothing runs until Send.
    public class NewThreadCommand : T3Command
    {
        public NewThreadCommand()
            : base("New Thread", "Opens T3 Code's new-thread draft, the same as the sidebar button. Uses the app's New thread shortcut (Ctrl+Alt+N by default).", Faces.NewThread, requiresHold: false)
        {
        }

        protected override Task<String> ExecuteAsync(T3Settings settings, CancellationToken ct) =>
            Task.FromResult(T3Desktop.NewThread());
    }
}
