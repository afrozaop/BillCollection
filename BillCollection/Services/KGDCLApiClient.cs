using System.Net.Http.Headers;
using System.Text;
using BillCollection.Interfaces;
using BillCollection.Models.KGDCL;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    public class KGDCLApiClient : IKGDCLApiClient
    {
        public const string ClientName = "KGDCL";
        public const string ReconClientName = "KGDCL-Recon";

        private const int MaxLoggedBody = 2000;

        private readonly IHttpClientFactory _factory;
        private readonly KGDCLOptions _options;
        private readonly ILogger<KGDCLApiClient> _logger;

        public KGDCLApiClient(
            IHttpClientFactory factory,
            IOptions<KGDCLOptions> options,
            ILogger<KGDCLApiClient> logger)
        {
            _factory = factory;
            _options = options.Value;
            _logger = logger;
        }

        // ------------------------------------------------------------------ how a parsed answer becomes a typed one

        private static T Envelope<T>(KGDCLParsedResponse p) where T : KGDCLEnvelope, new() => new()
        {
            Timestamp = p.Timestamp,
            Status = p.Status,
            StatusCode = p.StatusCode,
            Message = p.Message
        };

        private static Func<KGDCLParsedResponse, KGDCLListResponse<TItem>> ListOf<TItem>(
            Func<IReadOnlyDictionary<string, string>, TItem> map) =>
            p =>
            {
                var response = Envelope<KGDCLListResponse<TItem>>(p);
                response.Content = p.Rows.Select(r => map(r)).ToList();
                return response;
            };

        private static KGDCLPayResponse PayResponse(KGDCLParsedResponse p)
        {
            var response = Envelope<KGDCLPayResponse>(p);
            if (!string.IsNullOrWhiteSpace(p.TxId)) response.Content = new KGDCLPayContent { TxId = p.TxId };
            return response;
        }

        // ------------------------------------------------------------------ bill queries

        public Task<KGDCLApiResult<KGDCLListResponse<KGDCLNonMeteredBill>>> GetNonMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, KGDCLRequestBuilder.NonMeteredBill(customerCode, mobileNo), ClientName, ListOf(KGDCLNonMeteredBill.From), ct);

        public Task<KGDCLApiResult<KGDCLListResponse<KGDCLMeteredBill>>> GetMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, KGDCLRequestBuilder.MeteredBill(customerCode, mobileNo), ClientName, ListOf(KGDCLMeteredBill.From), ct);

        public Task<KGDCLApiResult<KGDCLListResponse<KGDCLMeteredBill>>> GetMeteredPartialBillAsync(string customerCode, string mobileNo, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, KGDCLRequestBuilder.MeteredPartialBill(customerCode, mobileNo), ClientName, ListOf(KGDCLMeteredBill.From), ct);

        public Task<KGDCLApiResult<KGDCLListResponse<KGDCLDemandNote>>> GetDemandNoteAsync(string customerCode, string mobileNo, string demandNoteCode, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, KGDCLRequestBuilder.DemandNote(customerCode, mobileNo, demandNoteCode), ClientName, ListOf(KGDCLDemandNote.From), ct);

        // ------------------------------------------------------------------ payment

        public async Task<KGDCLApiResult<KGDCLPayResponse>> PayAsync(string relativeUrl, CancellationToken ct = default)
        {
            if (!KGDCLRequestBuilder.IsAllowedPayPath(relativeUrl))
                throw new ArgumentException("This is not a KGDCL payment URL.", nameof(relativeUrl));

            var result = await SendAsync(HttpMethod.Post, relativeUrl, ClientName, PayResponse, ct);

            if (result.IsHttpSuccess)
            {
                var hasTxId = !string.IsNullOrWhiteSpace(result.Data?.Content?.TxId);

                // envelope style: HTTP 200 with statusCode "500" inside = KGDCL's own server failed while booking;
                // whether the payment was booked is unknown (the old application reconciled in exactly this case)
                if (!hasTxId && result.StatusCode == "500")
                    result.OutcomeUnknown = true;

                // an answer with neither a transaction id nor a message tells us nothing
                if (!hasTxId && string.IsNullOrWhiteSpace(result.Message))
                    result.OutcomeUnknown = true;
            }

            return result;
        }

        // ------------------------------------------------------------------ reconcile

        public Task<KGDCLApiResult<KGDCLListResponse<KGDCLReconcileRow>>> ReconcileByCustomerAsync(string customerCode, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, KGDCLRequestBuilder.ReconcileByCustomer(customerCode, _options.BankName), ReconClientName, ListOf(KGDCLReconcileRow.From), ct);

        public Task<KGDCLApiResult<KGDCLListResponse<KGDCLReconcileRow>>> ReconcileByBankAsync(DateTime date, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, KGDCLRequestBuilder.ReconcileByBank(date, _options.BankName), ReconClientName, ListOf(KGDCLReconcileRow.From), ct);

        // ------------------------------------------------------------------

        private async Task<KGDCLApiResult<T>> SendAsync<T>(
            HttpMethod method, string relativeUrl, string clientName,
            Func<KGDCLParsedResponse, T> map, CancellationToken ct)
            where T : KGDCLEnvelope
        {
            var result = new KGDCLApiResult<T>();
            var isPost = method == HttpMethod.Post;

            using var client = _factory.CreateClient(clientName);
            using var request = new HttpRequestMessage(method, relativeUrl);

            // Basic authentication; the header is never logged.
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.UserId}:{_options.Password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            _logger.LogInformation("KGDCL >> {Method} {Path}", method.Method, relativeUrl);

            string body;
            try
            {
                using var response = await client.SendAsync(request, ct);
                result.Reached = true;
                result.HttpStatus = (int)response.StatusCode;
                body = await response.Content.ReadAsStringAsync(ct);
            }
            catch (HttpRequestException ex)
            {
                _logger.LogWarning(ex, "KGDCL unreachable: {Method} {Path}", method.Method, relativeUrl);
                result.Message = "KGDCL server is currently unreachable. Please check the network / VPN connectivity.";
                result.OutcomeUnknown = isPost;
                return result;
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "KGDCL time-out: {Method} {Path}", method.Method, relativeUrl);
                result.Message = "KGDCL server did not respond in time.";
                result.OutcomeUnknown = isPost;
                return result;
            }

            result.RawBody = body;

            _logger.LogInformation("KGDCL << {Path} HTTP {Http} {Body}", relativeUrl, result.HttpStatus,
                body.Length > MaxLoggedBody ? body[..MaxLoggedBody] + "..." : body);

            var parsed = KGDCLResponseParser.Parse(body);

            if (parsed.IsUnreadable)
            {
                // the full address goes to the log (it holds no password); the screen gets the path that was asked for
                var target = client.BaseAddress != null ? new Uri(client.BaseAddress, relativeUrl).ToString() : relativeUrl;

                _logger.LogWarning(
                    "KGDCL answered HTTP {Http} with a body that cannot be read. Request: {Method} {Url}",
                    result.HttpStatus, method.Method, target);

                result.Message =
                    $"Unexpected response from KGDCL (HTTP {result.HttpStatus}) to {method.Method} {relativeUrl}" +
                    (result.HttpStatus == 404 ? " - the KGDCL address (BaseUrl) may be wrong." : ".");
                result.OutcomeUnknown = isPost && (result.HttpStatus >= 500 || result.IsHttpSuccess);
                return result;
            }

            result.StatusCode = parsed.StatusCode;
            result.Message = parsed.Message;

            // the data shape is only trusted for HTTP 2xx; an error answer carries just a message ({"Error": ...})
            if (result.IsHttpSuccess) result.Data = map(parsed);

            if (isPost && result.HttpStatus >= 500) result.OutcomeUnknown = true;

            return result;
        }
    }
}
