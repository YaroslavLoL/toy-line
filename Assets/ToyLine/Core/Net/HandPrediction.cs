using System;
using System.Collections.Generic;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// What a client shows in its player's hand before the host has answered. The run itself only changes with the
    /// host's steps; this keeps the commands on their way (sent, or accepted but not in a step yet) and replays their
    /// effect on the hand: a Grab puts the part in hand at once (and hides it on the belt), a Place or Scrap empties
    /// it. A refusal drops the command, so the hand goes back to what the run says; a Grab refused with
    /// <c>"snatched"</c> (a teammate was first) is reported by <see cref="Snatched"/>.
    /// </summary>
    public sealed class HandPrediction
    {
        private sealed class Pending
        {
            public int Seq;
            public Command Command;
            public PartStack Part;
            public bool Accepted;
        }

        private readonly List<Pending> _pending = new List<Pending>();

        /// <summary>A command the host refused (the hand shakes), with the host's reason.</summary>
        public event Action<Command, CommandResult> Refused;

        /// <summary>A part we grabbed had already been taken by someone else.</summary>
        public event Action<Command> Snatched;

        /// <summary>Commands not yet seen in a step.</summary>
        public int Count { get { return _pending.Count; } }

        /// <summary>The hand to show: the run's, with our commands on their way applied.</summary>
        public PartStack Hand(RunSession run, int me)
        {
            var hand = run.Players[me].Hand;
            foreach (var p in _pending)
            {
                switch (p.Command.Type)
                {
                    case CommandType.Grab:
                        if (hand.IsEmpty) hand = p.Part;
                        break;
                    case CommandType.Place:
                    case CommandType.Scrap:
                        hand = default(PartStack);
                        break;
                }
            }
            return hand;
        }

        /// <summary>A belt part we have grabbed and the run does not know yet: not drawn on the belt.</summary>
        public bool Takes(int instanceId)
        {
            foreach (var p in _pending)
                if (p.Command.Type == CommandType.Grab && p.Command.InstanceId == instanceId) return true;
            return false;
        }

        /// <summary>
        /// Refuses at once what the predicted hand rules out (a Grab with a full hand or of a part that is gone, a Place
        /// or Scrap with an empty hand). Null: send it.
        /// </summary>
        public CommandResult? Check(RunSession run, int me, Command c)
        {
            var hand = Hand(run, me);
            switch (c.Type)
            {
                case CommandType.Grab:
                    if (!hand.IsEmpty) return CommandResult.Reject("hand is full");
                    if (run.FindOnBelt(c.InstanceId) == null || Takes(c.InstanceId)) return CommandResult.Reject("snatched");
                    return null;
                case CommandType.Place:
                case CommandType.Scrap:
                    if (hand.IsEmpty) return CommandResult.Reject("hand is empty");
                    return null;
                default:
                    return null;
            }
        }

        /// <summary>The command went to the host as number <paramref name="seq"/>.</summary>
        public void Sent(int seq, Command c, RunSession run)
        {
            var part = default(PartStack);
            if (c.Type == CommandType.Grab)
            {
                var onBelt = run.FindOnBelt(c.InstanceId);
                if (onBelt != null) part = onBelt.Stack;
            }
            _pending.Add(new Pending { Seq = seq, Command = c.Clone(), Part = part });
        }

        /// <summary>The host's answer. Accepted commands stay until their step is applied.</summary>
        public void Answered(int seq, CommandResult result)
        {
            int i = _pending.FindIndex(p => p.Seq == seq);
            if (i < 0) return;
            var p = _pending[i];
            if (result.Accepted)
            {
                p.Accepted = true;
                return;
            }
            _pending.RemoveAt(i);
            if (p.Command.Type == CommandType.Grab && result.Reason == "snatched" && Snatched != null) Snatched(p.Command);
            if (Refused != null) Refused(p.Command, result);
        }

        /// <summary>
        /// A step applied this command of our player: the oldest accepted one is now in the run (the host applies our
        /// commands in the order we sent them, and answers before the step goes out).
        /// </summary>
        public void Applied(Command c, int me)
        {
            if (c.Player != me || c.Type == CommandType.Leave) return;
            int i = _pending.FindIndex(p => p.Accepted);
            if (i >= 0) _pending.RemoveAt(i);
        }

        /// <summary>The run was replaced (snapshot, new run): nothing is on its way any more.</summary>
        public void Clear() { _pending.Clear(); }
    }
}
