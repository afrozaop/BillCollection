using BillCollection.Models.BREB;

namespace BillCollection.Interfaces
{
    public interface IBREBPasswordService
    {
        BREBPasswordStatus GetStatus();

        /// <summary>Calls BREB /authenticate/changepassword, then stores the new password.</summary>
        Task<BREBPasswordResult> ChangeAtBrebAsync(string newPassword, string? changedBy, CancellationToken cancellationToken = default);

        /// <summary>Stores a password WITHOUT calling BREB (BREB staff changed it, or the answer to a change was lost).</summary>
        BREBPasswordResult StoreOnly(string newPassword, string? changedBy);

        /// <summary>Full login with the current password (counts as one login of the daily limit).</summary>
        Task<BREBPasswordResult> TestConnectionAsync(CancellationToken cancellationToken = default);

        BREBPasswordResult UseAppSettingsPassword();
    }
}
