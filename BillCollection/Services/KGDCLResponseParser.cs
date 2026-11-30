using System.Text.Json;
using System.Text.RegularExpressions;

namespace BillCollection.Services
{
    /// <summary>What KGDCL's answer contained, whichever of its two known shapes it came in.</summary>
    public sealed class KGDCLParsedResponse
    {
        /// <summary>false = the body was not JSON (an HTML error page, empty, ...). Message / TxId may still have been found.</summary>
        public bool IsJson { get; set; }

        /// <summary>"Message", "Messages" (KGDCL's own spelling in places), "message" or "Error".</summary>
        public string? Message { get; set; }
        public string? StatusCode { get; set; }
        public string? Status { get; set; }
        public string? Timestamp { get; set; }

        /// <summary>"TxID" of the document, or content.txId of the envelope style.</summary>
        public string? TxId { get; set; }

        /// <summary>The data records. Keys are normalised (letters and digits only, lower case), see <see cref="KGDCLResponseParser.Norm"/>.</summary>
        public List<Dictionary<string, string>> Rows { get; } = new();

        /// <summary>The body could not be understood at all.</summary>
        public bool IsUnreadable => !IsJson && TxId == null && Message == null;
    }

    /// <summary>
    /// KGDCL's answers exist in two shapes and the live server may use either:
    ///   official document v1.3.0:  [ { "Name": ..., "Current Total (Surch Incl.)": 650, ... } ]  /  { "Message": "..." }  /  { "Message": "...", "TxID": "..." }  /  { "Error": "..." }
    ///   envelope (old application): { "timestamp", "status", "statusCode", "message", "content": [ ... ] | { "txId": ... } }
    /// Keys differ in case and spacing between versions ("NAME"/"Name", "Current Total(Surch Incl.)"/"Current Total (Surch Incl.)"),
    /// so every key is normalised before it is looked up.
    /// </summary>
    public static class KGDCLResponseParser
    {
        private static readonly Regex TxIdPattern = new("\"tx_?id\"\\s*:\\s*\"?([0-9A-Za-z\\-]+)\"?", RegexOptions.IgnoreCase | RegexOptions.Compiled);
        private static readonly Regex MessagePattern = new("\"(?:message|messages|error)\"\\s*:\\s*\"([^\"]*)\"", RegexOptions.IgnoreCase | RegexOptions.Compiled);

        /// <summary>"Current Total (Surch Incl.)" and "Current Total(Surch Incl.)" both become "currenttotalsurchincl".</summary>
        public static string Norm(string key) =>
            new string(key.Where(char.IsLetterOrDigit).ToArray()).ToLowerInvariant();

        public static string? Get(IReadOnlyDictionary<string, string> row, params string[] normalisedKeys)
        {
            foreach (var key in normalisedKeys)
                if (row.TryGetValue(key, out var value) && !string.IsNullOrWhiteSpace(value))
                    return value.Trim();

            return null;
        }

        public static KGDCLParsedResponse Parse(string? body)
        {
            var p = new KGDCLParsedResponse();
            if (string.IsNullOrWhiteSpace(body)) return p;

            JsonElement root;
            try
            {
                using var doc = JsonDocument.Parse(body, new JsonDocumentOptions { AllowTrailingCommas = true });
                root = doc.RootElement.Clone();
            }
            catch (JsonException)
            {
                // The sample answers of the document are not even valid JSON (a comma is missing between "Message" and "TxID"):
                // do not lose a payment because of that.
                var tx = TxIdPattern.Match(body);
                var msg = MessagePattern.Match(body);
                if (tx.Success) p.TxId = tx.Groups[1].Value;
                if (msg.Success) p.Message = msg.Groups[1].Value;
                return p;
            }

            p.IsJson = true;

            if (root.ValueKind == JsonValueKind.Array)
            {
                foreach (var element in root.EnumerateArray())
                    if (element.ValueKind == JsonValueKind.Object) p.Rows.Add(Flatten(element));
            }
            else if (root.ValueKind == JsonValueKind.Object)
            {
                ReadObject(root, p);
            }

            return p;
        }

        private static void ReadObject(JsonElement obj, KGDCLParsedResponse p)
        {
            var top = new Dictionary<string, string>();
            string? error = null;

            foreach (var property in obj.EnumerateObject())
            {
                var key = Norm(property.Name);
                var value = property.Value;

                if (key == "content")
                {
                    ReadContent(value, p);
                    continue;
                }

                var text = Scalar(value);
                if (text == null) continue;

                switch (key)
                {
                    case "message":
                    case "messages":
                        p.Message ??= text;
                        break;
                    case "error":
                    case "errormessage":
                        error ??= text;
                        break;
                    case "statuscode":
                        p.StatusCode = text;
                        break;
                    case "status":
                        p.Status = text;
                        break;
                    case "timestamp":
                        p.Timestamp = text;
                        break;
                    case "txid":
                        p.TxId ??= text;
                        break;
                    default:
                        top[key] = text;
                        break;
                }
            }

            p.Message ??= error;

            // a plain object with data in it (not a message): one record
            if (p.Rows.Count == 0 && top.Count > 0 && p.Message == null) p.Rows.Add(top);
        }

        private static void ReadContent(JsonElement content, KGDCLParsedResponse p)
        {
            switch (content.ValueKind)
            {
                case JsonValueKind.Array:
                    foreach (var element in content.EnumerateArray())
                        if (element.ValueKind == JsonValueKind.Object) p.Rows.Add(Flatten(element));
                    break;

                case JsonValueKind.Object:
                    var row = Flatten(content);
                    if (row.TryGetValue("txid", out var tx) && !string.IsNullOrWhiteSpace(tx)) p.TxId ??= tx;
                    p.Rows.Add(row);
                    break;
            }
        }

        private static Dictionary<string, string> Flatten(JsonElement obj)
        {
            var row = new Dictionary<string, string>();

            foreach (var property in obj.EnumerateObject())
            {
                var text = Scalar(property.Value);
                if (text != null) row[Norm(property.Name)] = text;
            }

            return row;
        }

        private static string? Scalar(JsonElement value) => value.ValueKind switch
        {
            JsonValueKind.String => value.GetString(),
            JsonValueKind.Number => value.GetRawText(),
            JsonValueKind.True => "true",
            JsonValueKind.False => "false",
            _ => null
        };
    }
}
