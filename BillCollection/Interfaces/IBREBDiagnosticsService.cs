using BillCollection.Models.BREB;

namespace BillCollection.Interfaces
{
    public interface IBREBDiagnosticsService
    {
        /// <summary>Read-only checks of the ICBS API against the specification. Never submits, acknowledges or disputes a payment.</summary>
        Task<BREBDiagnosticsReport> RunAsync(BREBDiagnosticsInput input, CancellationToken cancellationToken = default);

        /// <summary>Plain text of a report (no passwords, no tokens) to send to BREB support.</summary>
        string ToText(BREBDiagnosticsReport report);
    }
}
