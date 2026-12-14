using System;
using System.Reflection;

namespace ALEFirewall.App
{
    /// <summary>Reads text embedded at build time (the changelog).</summary>
    internal static class EmbeddedText
    {
        public static string? Read(string resourceName)
        {
            using (var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(resourceName))
            {
                if (stream == null)
                {
                    return null;
                }

                using (var reader = new System.IO.StreamReader(stream))
                {
                    return reader.ReadToEnd();
                }
            }
        }
    }
}
