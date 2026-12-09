using System;
using System.Collections.Generic;
using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Linq;
using Newtonsoft.Json.Serialization;

namespace ToyLine.Core.Net
{
    /// <summary>
    /// Messages ↔ JSON text: <c>{"t":"Step","round":3,"buildTick":120,…}</c>. Field names are camelCase and enums are
    /// strings, as in the data files. Default values (0, false, null) are left out to keep the 20-a-second messages
    /// small; reading puts them back. Only the types listed here can be read, so the type name never picks a class
    /// by itself.
    /// </summary>
    public static class Wire
    {
        public const string TypeKey = "t";

        /// <summary>Every message type. A new <see cref="NetMessage"/> must be added here (a test checks).</summary>
        public static readonly Type[] Messages =
        {
            typeof(Hello), typeof(Welcome), typeof(Reject), typeof(Bye), typeof(KeepAlive),
            typeof(LobbyState), typeof(LobbyReady), typeof(Start), typeof(BackToLobby),
            typeof(Cmd), typeof(CmdResult), typeof(HeroInput), typeof(Step), typeof(Continue), typeof(Vote), typeof(VoteState), typeof(PlayerLeft),
            typeof(Checksum), typeof(ResyncRequest), typeof(Snapshot),
            typeof(Cursor), typeof(Ping),
        };

        private static readonly Dictionary<string, Type> ByName = BuildIndex();
        private static readonly JsonSerializer Serializer = CreateSerializer();

        public static string Write(NetMessage message)
        {
            if (message == null) throw new ArgumentNullException("message");
            string name = message.GetType().Name;
            if (!ByName.ContainsKey(name)) throw new ArgumentException("not a wire message: " + name);
            var o = JObject.FromObject(message, Serializer);
            o.AddFirst(new JProperty(TypeKey, name));
            return o.ToString(Formatting.None);
        }

        /// <summary>Reads a message; throws <see cref="FormatException"/> on bad JSON, an unknown type or an unknown field.</summary>
        public static NetMessage Read(string text)
        {
            JObject o;
            try
            {
                o = JObject.Parse(text);
            }
            catch (JsonException e)
            {
                throw new FormatException("bad message JSON: " + e.Message, e);
            }
            var nameToken = o[TypeKey] as JValue;
            var name = nameToken != null ? nameToken.Value as string : null;
            Type type;
            if (name == null || !ByName.TryGetValue(name, out type)) throw new FormatException("unknown message type: " + (name ?? "(none)"));
            o.Remove(TypeKey);
            try
            {
                return (NetMessage)o.ToObject(type, Serializer);
            }
            catch (JsonException e)
            {
                throw new FormatException("bad " + name + ": " + e.Message, e);
            }
        }

        /// <summary>Like <see cref="Read"/>, but returns false with the reason instead of throwing.</summary>
        public static bool TryRead(string text, out NetMessage message, out string error)
        {
            try
            {
                message = Read(text);
                error = null;
                return true;
            }
            catch (FormatException e)
            {
                message = null;
                error = e.Message;
                return false;
            }
        }

        private static Dictionary<string, Type> BuildIndex()
        {
            var index = new Dictionary<string, Type>();
            foreach (var t in Messages) index.Add(t.Name, t);
            return index;
        }

        private static JsonSerializer CreateSerializer()
        {
            var s = new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
                MissingMemberHandling = MissingMemberHandling.Error,
                NullValueHandling = NullValueHandling.Ignore,
                DefaultValueHandling = DefaultValueHandling.Ignore,
            };
            s.Converters.Add(new StringEnumConverter());
            return JsonSerializer.Create(s);
        }
    }
}
