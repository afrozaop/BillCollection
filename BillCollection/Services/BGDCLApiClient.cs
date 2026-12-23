using System.Net.Http.Headers;
using System.Text;
using BillCollection.Interfaces;
using BillCollection.Models.BGDCL;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    public class BGDCLApiClient : IBGDCLApiClient
    {
        public const string ClientName = "BGDCL";
        public const string ReconClientName = "BGDCL-Recon";

        private const int MaxLoggedBody = 2000;

        private readonly IHttpClientFactory _factory;
        private readonly BGDCLOptions _options;
        private readonly ILogger<BGDCLApiClient> _logger;

        public BGDCLApiClient(
            IHttpClientFactory factory,
            IOptions<BGDCLOptions> options,
            ILogger<BGDCLApiClient> logger)
        {
            _factory = factory;
            _options = options.Value;
            _logger = logger;
        }

        // ------------------------------------------------------------------ how a parsed answer becomes a typed one

        private static T Envelope<T>(BGDCLParsedResponse p) where T : BGDCLEnvelope, new() => new()
        {
            Timestamp = p.Timestamp,
            Status = p.Status,
            StatusCode = p.StatusCode,
            Message = p.Message
        };

        private static Func<BGDCLParsedResponse, BGDCLListResponse<TItem>> ListOf<TItem>(
            Func<IReadOnlyDictionary<string, string>, TItem> map) =>
            p =>
            {
                var response = Envelope<BGDCLListResponse<TItem>>(p);
                response.Content = p.Rows.Select(r => map(r)).ToList();
                return response;
            };

        private static BGDCLPayResponse PayResponse(BGDCLParsedResponse p)
        {
            var response = Envelope<BGDCLPayResponse>(p);
            if (!string.IsNullOrWhiteSpace(p.TxId)) response.Content = new BGDCLPayContent { TxId = p.TxId };
            return response;
        }

        // ------------------------------------------------------------------ bill queries

        public Task<BGDCLApiResult<BGDCLListResponse<BGDCLNonMeteredBill>>> GetNonMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, BGDCLRequestBuilder.NonMeteredBill(customerCode, mobileNo), ClientName, ListOf(BGDCLNonMeteredBill.From), ct);

        public Task<BGDCLApiResult<BGDCLListResponse<BGDCLMeteredBill>>> GetMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, BGDCLRequestBuilder.MeteredBill(customerCode, mobileNo), ClientName, ListOf(BGDCLMeteredBill.From), ct);

        public Task<BGDCLApiResult<BGDCLListResponse<BGDCLMeteredBill>>> GetMeteredPartialBillAsync(string customerCode, string mobileNo, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, BGDCLRequestBuilder.MeteredPartialBill(customerCode, mobileNo), ClientName, ListOf(BGDCLMeteredBill.From), ct);

        public Task<BGDCLApiResult<BGDCLListResponse<BGDCLDemandNote>>> GetDemandNoteAsync(string customerCode, string mobileNo, string demandNoteCode, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, BGDCLRequestBuilder.DemandNote(customerCode, mobileNo, demandNoteCode), ClientName, ListOf(BGDCLDemandNote.From), ct);

        // ------------------------------------------------------------------ payment

        public async Task<BGDCLApiResult<BGDCLPayResponse>> PayAsync(string relativeUrl, CancellationToken ct = default)
        {
            if (!BGDCLRequestBuilder.IsAllowedPayPath(relativeUrl))
                throw new ArgumentException("This is not a BGDCL payment URL.", nameof(relativeUrl));

            var result = await SendAsync(HttpMethod.Post, relativeUrl, ClientName, PayResponse, ct);

            if (result.IsHttpSuccess)
            {
                var hasTxId = !string.IsNullOrWhiteSpace(result.Data?.Content?.TxId);

                // envelope style: HTTP 200 with statusCode "500" inside = BGDCL's own server failed while booking;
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

        public Task<BGDCLApiResult<BGDCLListResponse<BGDCLReconcileRow>>> ReconcileByCustomerAsync(string customerCode, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, BGDCLRequestBuilder.ReconcileByCustomer(customerCode, _options.BankName), ReconClientName, ListOf(BGDCLReconcileRow.From), ct);

        public Task<BGDCLApiResult<BGDCLListResponse<BGDCLReconcileRow>>> ReconcileByBankAsync(DateTime date, CancellationToken ct = default) =>
            SendAsync(HttpMethod.Get, BGDCLRequestBuilder.ReconcileByBank(date, _options.BankName), ReconClientName, ListOf(BGDCLReconcileRow.From), ct);

        // ------------------------------------------------------------------

        private async Task<BGDCLApiResult<T>> SendAsync<T>(
            HttpMethod method, string relativeUrl, string clientName,
            Func<BGDCLParsedResponse, T> map, CancellationToken ct)
            where T : BGDCLEnvelope
        {
            var result = new BGDCLApiResult<T>();
            var isPost = method == HttpMethod.Post;

            using var client = _factory.CreateClient(clientName);
            using var request = new HttpRequestMessage(method, relativeUrl);

            // Basic authentication; the header is never logged.
            var credentials = Convert.ToBase64String(Encoding.UTF8.GetBytes($"{_options.UserId}:{_options.Password}"));
            request.Headers.Authorization = new AuthenticationHeaderValue("Basic", credentials);

            _logger.LogInformation("BGDCL >> {Method} {Path}", method.Method, relativeUrl);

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
                _logger.LogWarning(ex, "BGDCL unreachable: {Method} {Path}", method.Method, relativeUrl);
                result.Message = "BGDCL server is currently unreachable. Please check the network / VPN connectivity.";
                result.OutcomeUnknown = isPost;
                return result;
            }
            catch (TaskCanceledException ex) when (!ct.IsCancellationRequested)
            {
                _logger.LogWarning(ex, "BGDCL time-out: {Method} {Path}", method.Method, relativeUrl);
                result.Message = "BGDCL server did not respond in time.";
                result.OutcomeUnknown = isPost;
                return result;
            }

            result.RawBody = body;

            _logger.LogInformation("BGDCL << {Path} HTTP {Http} {Body}", relativeUrl, result.HttpStatus,
                body.Length > MaxLoggedBody ? body[..MaxLoggedBody] + "..." : body);

            var parsed = BGDCLResponseParser.Parse(body);

            if (parsed.IsUnreadable)
            {
                // the full address goes to the log (it holds no password); the screen gets the path that was asked for
                var target = client.BaseAddress != null ? new Uri(client.BaseAddress, relativeUrl).ToString() : relativeUrl;

                _logger.LogWarning(
                    "BGDCL answered HTTP {Http} with a body that cannot be read. Request: {Method} {Url}",
                    result.HttpStatus, method.Method, target);

                result.Message =
                    $"Unexpected response from BGDCL (HTTP {result.HttpStatus}) to {method.Method} {relativeUrl}" +
                    (result.HttpStatus == 404 ? " - the BGDCL address (BaseUrl) may be wrong." : ".");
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
