using System;

namespace TrackpadForceClick
{
    internal enum PreviewInput { Keyboard, Trackpad, Pen }

    // All transitions run on the main UI thread. A request is its own identity,
    // even for two consecutive presses from the same device.
    internal sealed class PreviewCoordinator
    {
        private Request active, pending;
        internal event Action ExplicitRequested;

        internal sealed class Request
        {
            internal readonly PreviewInput Input;
            internal PreviewSession Session { get; private set; }
            private readonly PreviewCoordinator owner;

            internal Request(PreviewCoordinator owner, PreviewInput input)
            {
                this.owner = owner;
                Input = input;
            }

            internal bool Pending { get { return owner.pending == this; } }
            internal bool Active { get { return owner.active == this; } }

            // Resolve posts its completion back to the UI thread. Attach before
            // returning to the message loop, including failure and cancellation.
            internal PreviewSession Open(Func<Action, PreviewSession> resolve)
            {
                if (!Pending || Session != null) return null;
                try
                {
                    Session = resolve(Present);
                    if (Session == null || Session.IsClosed || !Pending)
                    {
                        Cancel();
                        return null;
                    }
                    Session.Closed += Forget;
                    return Session;
                }
                catch
                {
                    Cancel();
                    throw;
                }
            }

            private void Present()
            {
                if (!Pending || Session == null || Session.IsClosed) return;
                var old = owner.active;
                owner.pending = null;
                owner.active = this;
                if (old != null) old.Cancel();
            }

            private void Forget()
            {
                if (Pending) owner.pending = null;
                if (Active) owner.active = null;
                if (Session != null) Session.Closed -= Forget;
            }

            internal void Cancel()
            {
                Forget();
                if (Session != null && !Session.IsClosed) Session.Close();
            }
        }

        internal PreviewSession Current { get { return active == null ? null : active.Session; } }
        internal PreviewInput? CurrentInput { get { return active == null ? (PreviewInput?)null : active.Input; } }
        internal PreviewInput? LoadingInput { get { return pending == null ? (PreviewInput?)null : pending.Input; } }
        internal bool CanHover
        {
            get { return (active == null || active.Input == PreviewInput.Pen) &&
                         (pending == null || pending.Input == PreviewInput.Pen); }
        }

        internal IntPtr CoveringWindow
        {
            get
            {
                var view = Current;
                if (view == null) return IntPtr.Zero;
                return active.Input == PreviewInput.Pen ? view.RetainedHoverLocalWindowHandle : view.RetainedLocalWindowHandle;
            }
        }

        internal Request Begin(PreviewInput input)
        {
            if (input == PreviewInput.Pen && !CanHover) return null;
            var previous = pending;
            var next = new Request(this, input);
            pending = next;
            if (previous != null) previous.Cancel();
            if (input != PreviewInput.Pen && ExplicitRequested != null) ExplicitRequested();
            return next;
        }

        // Disabling an input can cancel its pending work without touching a
        // different input's displayed file. Only the tray/exit cancels all.
        internal void Dismiss(PreviewInput? input = null)
        {
            var waiting = pending;
            var shown = active;
            if (waiting != null && (!input.HasValue || waiting.Input == input)) waiting.Cancel();
            if (shown != null && (!input.HasValue || shown.Input == input)) shown.Cancel();
        }
    }
}
