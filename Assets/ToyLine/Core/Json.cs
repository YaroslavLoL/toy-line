using Newtonsoft.Json;
using Newtonsoft.Json.Converters;
using Newtonsoft.Json.Serialization;

namespace ToyLine.Core
{
    /// <summary>Shared Newtonsoft settings: camelCase names, enums as strings, stable output.</summary>
    public static class Json
    {
        public static readonly JsonSerializerSettings Settings = Create(Formatting.None);
        public static readonly JsonSerializerSettings Pretty = Create(Formatting.Indented);

        private static JsonSerializerSettings Create(Formatting formatting)
        {
            var s = new JsonSerializerSettings
            {
                ContractResolver = new CamelCasePropertyNamesContractResolver(),
                Formatting = formatting,
                MissingMemberHandling = MissingMemberHandling.Error,
                NullValueHandling = NullValueHandling.Include,
                FloatFormatHandling = FloatFormatHandling.String,
            };
            s.Converters.Add(new StringEnumConverter());
            return s;
        }

        public static T Deserialize<T>(string json)
        {
            return JsonConvert.DeserializeObject<T>(json, Settings);
        }

        public static string Serialize(object value, bool pretty = false)
        {
            return JsonConvert.SerializeObject(value, pretty ? Pretty : Settings);
        }
    }
}
