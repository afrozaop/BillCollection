using System.Text.Json.Serialization;

namespace BillCollection.Models.BREB
{
    // ICBS /authenticate/changepassword (spec section 10)
    public class BREBChangePasswordRequest
    {
        public string CurrentPassword { get; set; } = string.Empty;
        public string NewPassword { get; set; } = string.Empty;
    }

    public class BREBChangePasswordData
    {
        [JsonConverter(typeof(BREBFlexibleStringConverter))]
        public string? Code { get; set; }
        public string? Message { get; set; }
    }

    public class BREBCredentialInfo
    {
        /// <summary>true = the password stored by the "BREB API Password" screen is used instead of appsettings.json.</summary>
        public bool UsingStoredPassword { get; set; }
        public DateTime? ChangedOn { get; set; }
        public string? ChangedBy { get; set; }
        public string StoragePath { get; set; } = string.Empty;

        /// <summary>The stored file exists but could not be read (damaged, or the encryption keys were lost).</summary>
        public bool StoredFileUnreadable { get; set; }
    }

    public class BREBPasswordStatus
    {
        public bool UseMock { get; set; }
        public string BaseUrl { get; set; } = string.Empty;
        public string Username { get; set; } = string.Empty;
        public BREBCredentialInfo Credential { get; set; } = new();
    }

    public class BREBPasswordResult
    {
        public bool Success { get; set; }

        /// <summary>BREB accepted the new password.</summary>
        public bool BrebChanged { get; set; }

        /// <summary>false = BREB has the new password but this server could not store it.</summary>
        public bool SavedLocally { get; set; } = true;

        public string Message { get; set; } = string.Empty;
    }
}
