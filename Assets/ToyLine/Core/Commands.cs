namespace ToyLine.Core
{
    public enum CommandType
    {
        Grab,
        Place,
        Scrap,
        ScrapToy,
        Ready,
        /// <summary>The player has left an online run (sent by the host only).</summary>
        Leave,
        /// <summary>The AI drives the player's hero in fights from now on (bots, tests), or no longer does.</summary>
        Autopilot,
        /// <summary>In a fight: what the player's hero does from this tick on, until the next Intent.</summary>
        Intent,
    }

    public enum PlaceTarget
    {
        Frame,
        Toy,
    }

    /// <summary>
    /// A player's action: in Build, and in a fight (<see cref="CommandType.Intent"/>). The only way players change a
    /// run, so a run is its seed plus its command log. Plain fields so it serializes as is (host-authoritative
    /// replication in M1).
    /// </summary>
    public sealed class Command
    {
        public CommandType Type;
        public int Player;
        /// <summary>Grab: the belt part.</summary>
        public int InstanceId;
        /// <summary>Place: a frame or a toy.</summary>
        public PlaceTarget Target;
        /// <summary>Place on a frame: whose frame (any player's).</summary>
        public int FramePlayer;
        /// <summary>Place on a frame: which of that player's frames.</summary>
        public int Frame;
        /// <summary>Place on a toy, ScrapToy.</summary>
        public int ToyId;
        /// <summary>Ready: the new state.</summary>
        public bool Ready;
        /// <summary>Autopilot: on or off.</summary>
        public bool On;
        /// <summary>Intent: the hero's new intent (null for every other command).</summary>
        public Intent? Intent;

        public static Command Grab(int player, int instanceId)
        {
            return new Command { Type = CommandType.Grab, Player = player, InstanceId = instanceId };
        }

        public static Command PlaceOnFrame(int player, int framePlayer, int frame)
        {
            return new Command { Type = CommandType.Place, Player = player, Target = PlaceTarget.Frame, FramePlayer = framePlayer, Frame = frame };
        }

        public static Command PlaceOnToy(int player, int toyId)
        {
            return new Command { Type = CommandType.Place, Player = player, Target = PlaceTarget.Toy, ToyId = toyId };
        }

        public static Command Scrap(int player)
        {
            return new Command { Type = CommandType.Scrap, Player = player };
        }

        public static Command ScrapToy(int player, int toyId)
        {
            return new Command { Type = CommandType.ScrapToy, Player = player, ToyId = toyId };
        }

        public static Command SetReady(int player, bool ready)
        {
            return new Command { Type = CommandType.Ready, Player = player, Ready = ready };
        }

        /// <summary>
        /// The player left an online run: their hand is lost, their frames freeze, they no longer count for "everyone is
        /// Ready", their toys stay and fight and the AI drives their hero. Only the host sends it, in Build or a fight.
        /// </summary>
        public static Command Leave(int player)
        {
            return new Command { Type = CommandType.Leave, Player = player };
        }

        public static Command SetAutopilot(int player, bool on)
        {
            return new Command { Type = CommandType.Autopilot, Player = player, On = on };
        }

        public static Command Steer(int player, Intent intent)
        {
            return new Command { Type = CommandType.Intent, Player = player, Intent = intent };
        }

        public Command Clone()
        {
            return (Command)MemberwiseClone();
        }

        public override string ToString()
        {
            switch (Type)
            {
                case CommandType.Grab: return "P" + Player + " Grab #" + InstanceId;
                case CommandType.Place:
                    return Target == PlaceTarget.Frame
                        ? "P" + Player + " Place frame " + FramePlayer + "." + Frame
                        : "P" + Player + " Place toy " + ToyId;
                case CommandType.Scrap: return "P" + Player + " Scrap";
                case CommandType.ScrapToy: return "P" + Player + " ScrapToy " + ToyId;
                case CommandType.Leave: return "P" + Player + " Leave";
                case CommandType.Autopilot: return "P" + Player + " Autopilot " + On;
                case CommandType.Intent: return "P" + Player + " Intent " + (Intent.HasValue ? Intent.Value.ToString() : "none");
                default: return "P" + Player + " Ready " + Ready;
            }
        }
    }

    public struct CommandResult
    {
        public bool Accepted;
        /// <summary>Why a command was rejected; null when accepted.</summary>
        public string Reason;

        public static CommandResult Ok { get { return new CommandResult { Accepted = true }; } }

        public static CommandResult Reject(string reason)
        {
            return new CommandResult { Accepted = false, Reason = reason };
        }

        public override string ToString() { return Accepted ? "Accepted" : "Rejected(" + Reason + ")"; }
    }

    /// <summary>
    /// An accepted command and the moment it was applied: before the Tick() of that tick of the phase (Build tick, or
    /// fight tick in <see cref="Phase.Battle"/>).
    /// </summary>
    public sealed class LoggedCommand
    {
        public int Round;
        public Phase Phase;
        public int Tick;
        public Command Command;
    }
}
