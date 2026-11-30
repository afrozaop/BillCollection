using BillCollection.Interfaces;
using BillCollection.Models.BREB;
using Microsoft.Extensions.Options;

namespace BillCollection.Services
{
    public class BREBPasswordService : IBREBPasswordService
    {
        private readonly IBREBApiClient _api;
        private readonly IBREBTokenProvider _tokens;
        private readonly IBREBCredentialStore _store;
        private readonly BREBOptions _options;
        private readonly ILogger<BREBPasswordService> _logger;

        public BREBPasswordService(
            IBREBApiClient api,
            IBREBTokenProvider tokens,
            IBREBCredentialStore store,
            IOptions<BREBOptions> options,
            ILogger<BREBPasswordService> logger)
        {
            _api = api;
            _tokens = tokens;
            _store = store;
            _options = options.Value;
            _logger = logger;
        }

        public BREBPasswordStatus GetStatus() => new()
        {
            UseMock = _options.UseMock,
            BaseUrl = _options.BaseUrl,
            Username = _options.Username,
            Credential = _store.GetInfo()
        };

        // NOTE: no password is ever put into a log message or into a result message.

        private static string? Validate(string? password)
        {
            if (string.IsNullOrEmpty(password)) return "The new password is required.";
            if (password.Length < 8) return "The new password must be at least 8 characters long.";
            if (password.Length > 64) return "The new password must not be longer than 64 characters.";
            if (password.Any(char.IsWhiteSpace)) return "The new password must not contain spaces.";
            return null;
        }

        private static BREBPasswordResult Fail(string message) => new() { Success = false, Message = message };

        private BREBPasswordResult TestModeResult() =>
            Fail("Test mode (UseMock = true): the BREB API is not connected, so nothing was changed.");

        public async Task<BREBPasswordResult> ChangeAtBrebAsync(
            string newPassword, string? changedBy, CancellationToken cancellationToken = default)
        {
            if (_options.UseMock) return TestModeResult();

            var problem = Validate(newPassword);
            if (problem != null) return Fail(problem);

            var current = _store.GetPassword();
            if (newPassword == current)
                return Fail("The new password must be different from the current BREB API password.");

            BREBApiResponse<BREBChangePasswordData> response;
            try
            {
                response = await _api.ChangePasswordAsync(
                    new BREBChangePasswordRequest { CurrentPassword = current, NewPassword = newPassword },
                    cancellationToken);
            }
            catch (BREBApiException ex) when (ex.OutcomeUnknown)
            {
                _logger.LogError(ex, "BREB API password change: no confirmation received.");
                return Fail(
                    "No confirmation was received from BREB: the password MAY have been changed. " +
                    "Press \"Test connection\". If it fails with \"Username or password is invalid\", " +
                    "the new password is active at BREB: use \"Store password only\" with the new password and test again.");
            }
            catch (BREBApiException ex)
            {
                // e.g. the login with the current password failed, BREB unreachable
                _logger.LogWarning("BREB API password change failed: {Reason}", ex.Message);
                return Fail(ex.Message);
            }

            if (!response.IsSuccess)
            {
                _logger.LogWarning("BREB rejected the API password change: {Reason}", response.ErrorText);
                return Fail("BREB rejected the change: " + response.ErrorText);
            }

            string? saveError = null;
            try
            {
                _store.SavePassword(newPassword, changedBy);
            }
            catch (Exception ex)
            {
                saveError = ex.Message;
                _logger.LogError(ex, "The new BREB API password could not be stored on this server.");
            }

            _tokens.InvalidateAll();
            _logger.LogInformation("BREB API password changed by {User}.", changedBy ?? "unknown");

            if (saveError == null)
            {
                return new BREBPasswordResult
                {
                    Success = true,
                    BrebChanged = true,
                    SavedLocally = true,
                    Message = "The BREB API password was changed and stored on this server (encrypted)."
                };
            }

            return new BREBPasswordResult
            {
                Success = true,
                BrebChanged = true,
                SavedLocally = false,
                Message =
                    "The password WAS changed at BREB, but it could NOT be stored on this server (" + saveError + "). " +
                    "The running application keeps working until it restarts. Write the new password into " +
                    "appsettings.json (BREB: Password) now, or fix the folder permission and use \"Store password only\"."
            };
        }

        public BREBPasswordResult StoreOnly(string newPassword, string? changedBy)
        {
            if (string.IsNullOrEmpty(newPassword)) return Fail("The password is required.");
            if (newPassword.Any(char.IsWhiteSpace)) return Fail("The password must not contain spaces.");

            try
            {
                _store.SavePassword(newPassword, changedBy);
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "The BREB API password could not be stored on this server.");
                _tokens.InvalidateAll();
                return new BREBPasswordResult
                {
                    Success = true,
                    SavedLocally = false,
                    Message = "The password is used by the running application, but it could NOT be stored on this server (" +
                              ex.Message + "). Put it into appsettings.json (BREB: Password) or fix the folder permission."
                };
            }

            _tokens.InvalidateAll();
            _logger.LogInformation("BREB API password stored (without calling BREB) by {User}.", changedBy ?? "unknown");

            return new BREBPasswordResult
            {
                Success = true,
                Message = "The password was stored. Press \"Test connection\" to check that BREB accepts it."
            };
        }

        public async Task<BREBPasswordResult> TestConnectionAsync(CancellationToken cancellationToken = default)
        {
            if (_options.UseMock) return TestModeResult();

            _tokens.InvalidateAll();   // force a real login with the current password

            try
            {
                await _tokens.GetAccessTokenAsync(cancellationToken);
                return new BREBPasswordResult { Success = true, Message = "Connected: BREB accepted the login." };
            }
            catch (BREBApiException ex)
            {
                return Fail(ex.Message);
            }
        }

        public BREBPasswordResult UseAppSettingsPassword()
        {
            try
            {
                _store.ClearStoredPassword();
            }
            catch (Exception ex)
            {
                return Fail("The stored password could not be removed: " + ex.Message);
            }

            _tokens.InvalidateAll();
            return new BREBPasswordResult
            {
                Success = true,
                Message = "The application uses the appsettings.json password again."
            };
        }
    }
}
