using BillCollection.Models.BGDCL;

namespace BillCollection.Interfaces
{
    /// <summary>Thin wrapper of the BGDCL (Bakhrabad Gas) bill collection API: HTTP Basic authentication, URL-based GET / POST.</summary>
    public interface IBGDCLApiClient
    {
        Task<BGDCLApiResult<BGDCLListResponse<BGDCLNonMeteredBill>>> GetNonMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default);
        Task<BGDCLApiResult<BGDCLListResponse<BGDCLMeteredBill>>> GetMeteredBillAsync(string customerCode, string mobileNo, CancellationToken ct = default);
        Task<BGDCLApiResult<BGDCLListResponse<BGDCLMeteredBill>>> GetMeteredPartialBillAsync(string customerCode, string mobileNo, CancellationToken ct = default);
        Task<BGDCLApiResult<BGDCLListResponse<BGDCLDemandNote>>> GetDemandNoteAsync(string customerCode, string mobileNo, string demandNoteCode, CancellationToken ct = default);

        /// <summary>POSTs a payment URL built by <c>BGDCLRequestBuilder</c> (only the known payment endpoints are accepted).</summary>
        Task<BGDCLApiResult<BGDCLPayResponse>> PayAsync(string relativeUrl, CancellationToken ct = default);

        /// <summary>BGDCL's transactions of this customer for TODAY (custWise; several are joined with commas).</summary>
        Task<BGDCLApiResult<BGDCLListResponse<BGDCLReconcileRow>>> ReconcileByCustomerAsync(string customerCode, CancellationToken ct = default);

        /// <summary>BGDCL's count and total of one day for the whole bank (bankWise): only after 3 pm, only for the last 7 days.</summary>
        Task<BGDCLApiResult<BGDCLListResponse<BGDCLReconcileRow>>> ReconcileByBankAsync(DateTime date, CancellationToken ct = default);
    }
}
