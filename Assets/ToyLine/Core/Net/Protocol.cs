using System.Collections.Generic;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// The online protocol (brief §6, "Мережева модель"). The host owns the run: clients send <see cref="Cmd"/>, the
    /// host applies what it accepts before a tick and sends every client a <see cref="Step"/> with those commands, and
    /// each client applies the steps in order to its own <see cref="RunSession"/>. In a fight each client also sends
    /// its hero's <see cref="HeroInput"/> every tick; the host applies one a tick per player and says in each step which
    /// it has applied, so the client can show its own hero ahead (<see cref="HeroPrediction"/>). The belt and the
    /// battles are deterministic, so nothing else about the run travels. Messages are JSON (<see cref="Wire"/>).
    /// </summary>
    public static class Protocol
    {
        /// <summary>Bump on any change to the messages or to how a run is replicated: other versions are refused.</summary>
        public const int Version = 3;
    }

    /// <summary>A message on the wire. Subclasses are plain fields only and are listed in <see cref="Wire"/>.</summary>
    public abstract class NetMessage
    {
    }

    // ---------------------------------------------------------------- handshake

    /// <summary>Client → host, first message. Peers differing in version, data or probe are refused.</summary>
    public sealed class Hello : NetMessage
    {
        public int Version;
        /// <summary><see cref="DataHash"/> of parts.json, balance.json and arenas.json.</summary>
        public ulong DataHash;
        /// <summary><see cref="DeterminismProbe"/>: does this build simulate exactly like the host's?</summary>
        public ulong Probe;
        public string Name;
    }

    /// <summary>Host → client: you are player <see cref="Player"/>.</summary>
    public sealed class Welcome : NetMessage
    {
        public int Player;
        public LobbyState Lobby;
    }

    /// <summary>Host → client: refused, with a reason for the player ("Different game version"). The host then disconnects.</summary>
    public sealed class Reject : NetMessage
    {
        public string Reason;
    }

    /// <summary>
    /// How every <see cref="Reject"/> reason starts, so a client can tell the player in their own words (the host's
    /// text is English and may carry details after the prefix).
    /// </summary>
    public static class Refusals
    {
        /// <summary>Another protocol version or other game data.</summary>
        public const string Version = "Different game version";
        /// <summary>Same data, but the determinism probe differs (a runtime that calculates differently).</summary>
        public const string Simulates = "This copy of the game simulates differently from the host's";
        public const string Started = "Run already started";
        public const string Full = "Lobby is full";
    }

    /// <summary>Either side, before disconnecting on purpose.</summary>
    public sealed class Bye : NetMessage
    {
        public string Reason;
    }

    /// <summary>Either side, after a second with nothing else to send, so silence means a lost peer (<see cref="NetTiming.TimeoutMs"/>).</summary>
    public sealed class KeepAlive : NetMessage
    {
    }

    // ---------------------------------------------------------------- lobby

    public sealed class LobbyPlayer
    {
        /// <summary>Player index: 0 is the host, then join order. Also the player's colour.</summary>
        public int Index;
        public string Name;
        public bool Ready;
        public bool Connected;
    }

    /// <summary>Host → each client, whenever the lobby changes. Indices close up when someone leaves the lobby.</summary>
    public sealed class LobbyState : NetMessage
    {
        public List<LobbyPlayer> Players;
        /// <summary>The receiver's own index in <see cref="Players"/>.</summary>
        public int You;
    }

    /// <summary>Client → host: ready (or not) in the lobby.</summary>
    public sealed class LobbyReady : NetMessage
    {
        public bool Ready;
    }

    /// <summary>Host → all: a run starts. Everyone creates <c>new RunSession(Seed, Players, …)</c>.</summary>
    public sealed class Start : NetMessage
    {
        public ulong Seed;
        public int Players;
    }

    /// <summary>Host → all: the run is over, back to the lobby with the same players.</summary>
    public sealed class BackToLobby : NetMessage
    {
    }

    // ---------------------------------------------------------------- run

    /// <summary>Client → host: a command (Build, or an intent in a fight). <see cref="Seq"/> counts the client's commands, for the answer.</summary>
    public sealed class Cmd : NetMessage
    {
        public int Seq;
        public Command Command;
    }

    /// <summary>Host → the command's author only. An accepted command also comes back in a <see cref="Step"/>.</summary>
    public sealed class CmdResult : NetMessage
    {
        public int Seq;
        public bool Accepted;
        public string Reason;
    }

    /// <summary>
    /// Host → all, once per tick of Build and of the fight: the commands the host applied before tick <see cref="Tick"/>
    /// of <see cref="Phase"/> in round <see cref="Round"/>, in order, then the heroes' new intents. The client applies
    /// them, then ticks. Every so often it carries the host's <see cref="RunSession.StateHash"/> after the tick, so a
    /// client notices a divergence early.
    /// </summary>
    public sealed class Step : NetMessage
    {
        public int Round;
        public Phase Phase;
        public int Tick;
        public List<Command> Commands;
        /// <summary>
        /// Fight steps: the intents that changed this tick from the players' <see cref="HeroInput"/>s, each a Steer the
        /// host applied after <see cref="Commands"/>. Null when none changed.
        /// </summary>
        public List<StepInput> Inputs;
        /// <summary>Fight steps: by player index, the last <see cref="HeroInput.Seq"/> the host has applied (0: none yet; always 0 for the host).</summary>
        public List<int> Acks;
        public ulong? HashAfter;
    }

    /// <summary>Bits of <see cref="HeroInput.B"/> and <see cref="StepInput.B"/>.</summary>
    public static class InputButtons
    {
        public const int Attack = 1;
        public const int Dash = 2;
        public const int Wind = 4;

        public static int Of(Intent i)
        {
            return (i.Attack ? Attack : 0) | (i.Dash ? Dash : 0) | (i.Wind ? Wind : 0);
        }

        public static Intent Intent(int mx, int my, int ax, int ay, int b)
        {
            return new Intent { MoveX = mx, MoveY = my, AimX = ax, AimY = ay, Attack = (b & Attack) != 0, Dash = (b & Dash) != 0, Wind = (b & Wind) != 0 };
        }
    }

    /// <summary>
    /// Client → host in a fight, once per tick of the client's own clock (20 a second, reliable): what its player's keys
    /// and mouse say for one tick. <see cref="Seq"/> counts the client's inputs (it only grows); the host applies
    /// them one a tick, in order, and names the last in each step's <see cref="Step.Acks"/>. Short names: 20 a second.
    /// </summary>
    public sealed class HeroInput : NetMessage
    {
        public int Seq;
        /// <summary>Walk direction, −1000..1000 each.</summary>
        public int Mx;
        public int My;
        /// <summary>Aim point, arena mils.</summary>
        public int Ax;
        public int Ay;
        /// <summary><see cref="InputButtons"/>.</summary>
        public int B;

        public static HeroInput Of(int seq, Intent i)
        {
            return new HeroInput { Seq = seq, Mx = i.MoveX, My = i.MoveY, Ax = i.AimX, Ay = i.AimY, B = InputButtons.Of(i) };
        }

        public Intent ToIntent() { return InputButtons.Intent(Mx, My, Ax, Ay, B); }
    }

    /// <summary>A player's new intent in a <see cref="Step"/> (<see cref="P"/>: the player).</summary>
    public sealed class StepInput
    {
        public int P;
        public int Mx;
        public int My;
        public int Ax;
        public int Ay;
        public int B;

        public static StepInput Of(int player, Intent i)
        {
            return new StepInput { P = player, Mx = i.MoveX, My = i.MoveY, Ax = i.AimX, Ay = i.AimY, B = InputButtons.Of(i) };
        }

        public Intent ToIntent() { return InputButtons.Intent(Mx, My, Ax, Ay, B); }
    }

    /// <summary>Host → all: leave the result of <see cref="Round"/>'s fight for the next round.</summary>
    public sealed class Continue : NetMessage
    {
        public int Round;
    }

    public enum VoteKind
    {
        Continue,
    }

    /// <summary>Client → host: my vote for leaving the fight's result.</summary>
    public sealed class Vote : NetMessage
    {
        public VoteKind Kind;
        public bool On;
    }

    /// <summary>Host → all: who has voted, by player index, out of <see cref="Voters"/> connected players.</summary>
    public sealed class VoteState : NetMessage
    {
        public int Round;
        public List<int> Continue;
        public int Voters;
    }

    /// <summary>Host → all: a player left; the host has applied <c>Leave</c> to the run.</summary>
    public sealed class PlayerLeft : NetMessage
    {
        public int Player;
    }

    // ---------------------------------------------------------------- consistency

    /// <summary>Client → host after each fight: the fight's checksum and the run's state hash.</summary>
    public sealed class Checksum : NetMessage
    {
        public int Round;
        public ulong Battle;
        public ulong State;
    }

    /// <summary>Client → host: my state differs from yours, send it.</summary>
    public sealed class ResyncRequest : NetMessage
    {
        public int Round;
        public Phase Phase;
        public int Tick;
    }

    /// <summary>Host → one client: the host's whole run (<c>RunSession.Snapshot</c>), to continue from.</summary>
    public sealed class Snapshot : NetMessage
    {
        public string State;
    }

    // ---------------------------------------------------------------- cosmetic (unreliable)

    /// <summary>
    /// Any → host → all, 20 times a second: where a player's pointer meets the table and the part in their hand as they
    /// see it. Only for drawing. Table coordinates (M1.5-A6), the same on every screen whatever its size: <see cref="X"/>
    /// across and <see cref="Y"/> away from the near edge, in thousandths of a table unit. Every machine seats its own
    /// bench first, so a point over a bench is given from that bench's left end (<see cref="Bench"/>: 1 + its player);
    /// <see cref="Bench"/> 0 is the shared table (belt, arena), from the table's middle.
    /// </summary>
    public sealed class Cursor : NetMessage
    {
        public int Player;
        public int Bench;
        public int X;
        public int Y;
        public string Held;
        public int Stars;
    }

    public enum PingTarget
    {
        Part,
        Toy,
        Cell,
    }

    /// <summary>
    /// Any → host → all: a ring and a "!" of the player's colour for 2 s on the table, at a belt part, a toy or a
    /// spot; <see cref="Bench"/>, <see cref="X"/> and <see cref="Y"/> as in <see cref="Cursor"/>.
    /// </summary>
    public sealed class Ping : NetMessage
    {
        public int Player;
        public PingTarget Target;
        /// <summary>The part's instance id or the toy's id.</summary>
        public int Id;
        public int Bench;
        public int X;
        public int Y;
    }
}
