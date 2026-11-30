namespace BillCollection.Interfaces
{
    public interface IBREBTokenProvider
    {
        /// <summary>Returns a valid access token (cached, refreshed or newly authenticated).</summary>
        Task<string> GetAccessTokenAsync(CancellationToken cancellationToken = default);

        /// <summary>Forget the cached access token (e.g. after a 401 from BREB).</summary>
        void InvalidateAccessToken();

        /// <summary>Forget access AND refresh token (e.g. after the password changed): the next call logs in again.</summary>
        void InvalidateAll();

        /// <summary>How the last login went (null before the first one).</summary>
        BillCollection.Models.BREB.BREBLoginInfo? LastLoginInfo { get; }
    }
}
