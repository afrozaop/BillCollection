using BillCollection.Models.BREB;

namespace BillCollection.Interfaces
{
    /// <summary>The password used to log in to the ICBS API: appsettings.json, or the one stored by the admin screen.</summary>
    public interface IBREBCredentialStore
    {
        string GetPassword();
        BREBCredentialInfo GetInfo();

        /// <summary>Uses the new password at once (memory) and stores it encrypted. Throws if the file cannot be written.</summary>
        void SavePassword(string newPassword, string? changedBy);

        /// <summary>Back to the appsettings.json password.</summary>
        void ClearStoredPassword();
    }
}
