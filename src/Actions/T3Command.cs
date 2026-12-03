namespace Loupedeck.T3RingsPlugin
{
    using System;
    using System.Threading;
    using System.Threading.Tasks;

    // One pressable T3 Code action. The face is drawn here (a dark tile with the action's glyph), and
    // the work runs once per press. On the Actions Ring a click is the confirmation; on a keypad the
    // actions that reach a remote (push and pull request) need a short hold instead.
    public abstract class T3Command : PluginDynamicCommand
    {
        protected const Int32 HoldMs = 700;
        private const Int32 StatusMs = 2600;
        private const Int32 DoubleFireMs = 800;

        private readonly String _glyph;
        private readonly Object _stateLock = new Object();
        private String _label;
        private String _tone;
        private Int64 _statusUntil;
        private Int64 _lastRunAt;
        private Int64 _downAt;
        private Int64 _blockedUntil;
        private Int64 _armUntil;
        private Int32 _running;

        protected T3Command(String displayName, String description, String glyph, Boolean requiresHold)
            : base(displayName: displayName, description: description, groupName: "T3 Code")
        {
            this._glyph = glyph;
            this.RequiresHold = requiresHold;
        }

        protected Boolean RequiresHold { get; }

        protected T3RingsPlugin Host => (T3RingsPlugin)this.Plugin;

        // What the press does. Throw a T3Exception with a sentence the face can show.
        protected abstract Task<String> ExecuteAsync(T3Settings settings, CancellationToken ct);

        protected override void RunCommand(String actionParameter)
        {
            // A direct command execution (Options+ UI, software trigger) has no hold time. Keep the
            // keypad's confirmation for the actions that reach a remote: the first call arms, the
            // second within five seconds runs. Physical presses never come through here first.
            if (!this.RequiresHold)
            {
                this.Start();
                return;
            }

            var now = Environment.TickCount64;
            if (Interlocked.Read(ref this._armUntil) > now)
            {
                Interlocked.Exchange(ref this._armUntil, 0);
                this.Start();
                return;
            }

            Interlocked.Exchange(ref this._armUntil, now + 5000);
            this.Flash("Press again to confirm", "hold");
        }

        protected override Boolean ProcessButtonEvent2(String actionParameter, DeviceButtonEvent2 buttonEvent)
        {
            // The Actions Ring opens with a hover and fires on Press; there is no hold gesture.
            if (buttonEvent.DeviceType.HasFlag(DeviceType.Loupedeck72))
            {
                if (buttonEvent.EventType == DeviceButtonEventType.Press)
                {
                    this.Start();
                }

                return true;
            }

            if (buttonEvent.EventType == DeviceButtonEventType.Press)
            {
                this._downAt = Environment.TickCount64;
                return true;
            }

            if (buttonEvent.EventType != DeviceButtonEventType.Release)
            {
                return true;
            }

            var downAt = Interlocked.Exchange(ref this._downAt, 0);
            var elapsed = downAt == 0 ? 0 : Environment.TickCount64 - downAt;
            var held = Math.Max(buttonEvent.PressDuration, (Int32)Math.Min(elapsed, 600_000));
            if (this.RequiresHold && held < HoldMs)
            {
                this.Flash("Hold to confirm", "hold");
                return true;
            }

            this.Start();
            return true;
        }

        private void Start()
        {
            var now = Environment.TickCount64;
            if (Interlocked.Read(ref this._blockedUntil) > now)
            {
                this.Flash("Check T3 Code first", "error");
                return;
            }

            while (true)
            {
                var last = Interlocked.Read(ref this._lastRunAt);
                if (now - last < DoubleFireMs)
                {
                    return;
                }

                if (Interlocked.CompareExchange(ref this._lastRunAt, now, last) == last)
                {
                    break;
                }
            }

            if (Interlocked.CompareExchange(ref this._running, 1, 0) != 0)
            {
                return;
            }

            _ = Task.Run(async () =>
            {
                try
                {
                    var label = await this.ExecuteAsync(this.Host.Settings, CancellationToken.None).ConfigureAwait(false);
                    this.Flash(label ?? "Done", "ok");
                }
                catch (T3Exception ex)
                {
                    // A dropped socket or timeout mid-action leaves the outcome unknown: don't let a
                    // second press run a commit or push again until the user checked T3 Code.
                    if (ex.UnknownOutcome)
                    {
                        Interlocked.Exchange(ref this._blockedUntil, Environment.TickCount64 + 120_000);
                    }

                    this.Flash(ex.Message, "error");
                    PluginLog.Warning($"{this.GetType().Name}: {ex.Message}");
                }
                catch (Exception ex)
                {
                    this.Flash("T3 Code didn't answer", "error");
                    PluginLog.Error(ex, $"{this.GetType().Name} failed");
                }
                finally
                {
                    Interlocked.Exchange(ref this._running, 0);
                }
            });
        }

        private void Flash(String label, String tone)
        {
            lock (this._stateLock)
            {
                this._label = label;
                this._tone = tone;
                this._statusUntil = Environment.TickCount64 + StatusMs;
            }

            this.Repaint();

            _ = Task.Delay(StatusMs + 250).ContinueWith(_ =>
            {
                lock (this._stateLock)
                {
                    if (Environment.TickCount64 >= this._statusUntil)
                    {
                        this._label = null;
                        this._tone = null;
                    }
                }

                this.Repaint();
            }, TaskScheduler.Default);
        }

        private void Repaint()
        {
            try
            {
                this.ActionImageChanged();
            }
            catch (Exception ex)
            {
                // The action can be gone while an async press is still finishing.
                PluginLog.Verbose(ex, "Couldn't repaint a T3 Rings action.");
            }
        }

        protected override String GetCommandDisplayName(String actionParameter, PluginImageSize imageSize)
        {
            lock (this._stateLock)
            {
                return this._label ?? base.GetCommandDisplayName(actionParameter, imageSize);
            }
        }

        protected override BitmapImage GetCommandImage(String actionParameter, PluginImageSize imageSize)
        {
            var pixels = imageSize switch
            {
                PluginImageSize.Width60 or PluginImageSize.Width60Pixels => 60,
                PluginImageSize.Width116 or PluginImageSize.Width116Pixels => 116,
                _ => 80,
            };

            String tone;
            lock (this._stateLock)
            {
                tone = Environment.TickCount64 < this._statusUntil ? this._tone : null;
                if (tone == null)
                {
                    this._label = null;
                }
            }

            return BitmapImage.FromSvg(Faces.Tile(pixels, this._glyph, tone, this.RequiresHold));
        }
    }
}

