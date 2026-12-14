using System.IO;
using System.Runtime.Serialization;
using System.Runtime.Serialization.Json;
using System.Text;

namespace ALEFirewall.Core.Broker
{
    /// <summary>
    /// JSON for the worker pipe, using <see cref="DataContractJsonSerializer"/>.
    /// </summary>
    /// <remarks>
    /// Part of the .NET Framework, so the protocol costs no extra package. One
    /// serializer instance is cached per message type because constructing it is
    /// far more expensive than serializing a short request.
    /// </remarks>
    internal static class BrokerJson
    {
        public static string Serialize<T>(T value)
        {
            lock (JsonCodec<T>.Gate)
            {
                using (var stream = new MemoryStream())
                {
                    JsonCodec<T>.Serializer.WriteObject(stream, value);
                    return Encoding.UTF8.GetString(stream.ToArray());
                }
            }
        }

        public static T? Deserialize<T>(string json) where T : class
        {
            try
            {
                lock (JsonCodec<T>.Gate)
                {
                    using (var stream = new MemoryStream(Encoding.UTF8.GetBytes(json)))
                    {
                        return JsonCodec<T>.Serializer.ReadObject(stream) as T;
                    }
                }
            }
            catch (SerializationException)
            {
                return null;
            }
            catch (System.Xml.XmlException)
            {
                return null;
            }
        }

        private static class JsonCodec<T>
        {
            public static readonly object Gate = new object();
            public static readonly DataContractJsonSerializer Serializer = new DataContractJsonSerializer(typeof(T));
        }
    }
}
