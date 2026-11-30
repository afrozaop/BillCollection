using BillCollection.Models.KGDCL;

namespace BillCollection.Interfaces
{
    /// <summary>Thin wrapper of the KGDCL (Karnaphuli Gas) bill collection API: HTTP Basic authentication, URL-based GET / POST.</summary>
    public interface IKGDCLApiClient
    {
        Task<KGDCLApiResult<KGDCLListResponse<KGDCLNonMeteredBill>>> GetNonMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default);
        Task<KGDCLApiResult<KGDCLListResponse<KGDCLMeteredBill>>> GetMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default);
        Task<KGDCLApiResult<KGDCLListResponse<KGDCLMeteredBill>>> GetMeteredPartialBillAsync(string customerCode, string mobileNo, CancellationToken ct = default);
        Task<KGDCLApiResult<KGDCLListResponse<KGDCLDemandNote>>> GetDemandNoteAsync(string customerCode, string mobileNo, string demandNoteCode, CancellationToken ct = default);

        /// <summary>POSTs a payment URL built by <c>KGDCLRequestBuilder</c> (only the known payment endpoints are accepted).</summary>
        Task<KGDCLApiResult<KGDCLPayResponse>> PayAsync(string relativeUrl, CancellationToken ct = default);

        /// <summary>KGDCL's transactions of this customer for TODAY (custWise; several are joined with commas).</summary>
        Task<KGDCLApiResult<KGDCLListResponse<KGDCLReconcileRow>>> ReconcileByCustomerAsync(string customerCode, CancellationToken ct = default);

        /// <summary>KGDCL's count and total of one day for the whole bank (bankWise): only after 3 pm, only for the last 7 days.</summary>
        Task<KGDCLApiResult<KGDCLListResponse<KGDCLReconcileRow>>> ReconcileByBankAsync(DateTime date, CancellationToken ct = default);
    }
}
