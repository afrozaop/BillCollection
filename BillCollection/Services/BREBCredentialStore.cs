using System.Text.Json;
using BillCollection.Interfaces;
using BillCollection.Models.BREB;
using Microsoft.AspNetCore.DataProtection;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    /// <summary>
    /// Keeps the ICBS API password that was changed from the admin screen, encrypted with ASP.NET Data
    /// Protection, in App_Data/breb-credentials.json. Without such a file the appsettings.json password is used.
    /// The password is never written to a log and never shown again.
    /// </summary>
    public class BREBCredentialStore : IBREBCredentialStore
    {
        private sealed class StoredFile
        {
            public string? Password { get; set; }          // protected
            public DateTime? ChangedOn { get; set; }
            public string? ChangedBy { get; set; }
        }

        private readonly object _lock = new();
        private readonly BREBOptions _options;
        private readonly IDataProtector _protector;
        private readonly ILogger<BREBCredentialStore> _logger;
        private readonly string _path;

        private string? _stored;
        private DateTime? _changedOn;
        private string? _changedBy;
        private bool _unreadable;

        public BREBCredentialStore(
            IOptions<BREBOptions> options,
            IDataProtectionProvider dataProtection,
            IHostEnvironment environment,
            ILogger<BREBCredentialStore> logger)
        {
            _options = options.Value;
            _logger = logger;
            _protector = dataProtection.CreateProtector("BillCollection.BREB.ApiPassword.v1");

            _path = string.IsNullOrWhiteSpace(_options.CredentialStorePath)
                ? Path.Combine(environment.ContentRootPath, "App_Data", "breb-credentials.json")
                : _options.CredentialStorePath!;

            Load();
        }

        private void Load()
        {
            try
            {
                if (!File.Exists(_path)) return;

                var file = JsonSerializer.Deserialize<StoredFile>(File.ReadAllText(_path));
                if (string.IsNullOrEmpty(file?.Password)) return;

                _stored = _protector.Unprotect(file.Password);
                _changedOn = file.ChangedOn;
                _changedBy = file.ChangedBy;
            }
            catch (Exception ex)
            {
                _unreadable = true;
                _stored = null;
                _logger.LogError(ex,
                    "The stored BREB API password could not be read ({Path}). The appsettings.json password is used.", _path);
            }
        }

        public string GetPassword()
        {
            lock (_lock)
            {
                return _stored ?? _options.Password;
            }
        }

        public BREBCredentialInfo GetInfo()
        {
            lock (_lock)
            {
                return new BREBCredentialInfo
                {
                    UsingStoredPassword = _stored != null,
                    ChangedOn = _changedOn,
                    ChangedBy = _changedBy,
                    StoragePath = _path,
                    StoredFileUnreadable = _unreadable
                };
            }
        }

        public void SavePassword(string newPassword, string? changedBy)
        {
            lock (_lock)
            {
                // the running application uses it at once, even if the file cannot be written
                _stored = newPassword;
                _changedOn = DateTime.Now;
                _changedBy = changedBy;
                _unreadable = false;

                var directory = Path.GetDirectoryName(_path);
                if (!string.IsNullOrEmpty(directory)) Directory.CreateDirectory(directory);

                var json = JsonSerializer.Serialize(new StoredFile
                {
                    Password = _protector.Protect(newPassword),
                    ChangedOn = _changedOn,
                    ChangedBy = changedBy
                });

                var temp = _path + ".tmp";
                File.WriteAllText(temp, json);
                File.Move(temp, _path, overwrite: true);
            }
        }

        public void ClearStoredPassword()
        {
            lock (_lock)
            {
                _stored = null;
                _changedOn = null;
                _changedBy = null;
                _unreadable = false;

                if (File.Exists(_path)) File.Delete(_path);
            }
        }
    }
}
