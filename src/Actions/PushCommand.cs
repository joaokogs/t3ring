namespace Loupedeck.T3RingsPlugin
{
    using System.Threading;
    using System.Threading.Tasks;

    // Pushes the open thread's branch. A keypad holds to confirm; the Actions Ring's click is the confirmation.
    public class PushCommand : T3Command
    {
        public PushCommand()
            : base("Push", "Pushes the branch of the thread open in T3 Code. Hold on a keypad to confirm.", Faces.Push, requiresHold: true)
        {
        }

        protected override Task<String> ExecuteAsync(T3Settings settings, CancellationToken ct) => T3Actions.GitAsync(settings, T3Actions.PushAction, ct);
    }
}
