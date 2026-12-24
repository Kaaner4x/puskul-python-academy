using System.Collections.Concurrent;
using System.Security.Cryptography;
using System.Text.RegularExpressions;
using ProjectA.Data.Repositories.Abstractions;
using ProjectA.Domain.Entities;
using ProjectA.Services.Abstractions;
using ProjectA.Services.DTOs;

namespace ProjectA.Services.Implementations;

public sealed partial class TeacherAuthService : ITeacherAuthService
{
    private const int SaltSize = 16;
    private const int KeySize = 32;
    private const int Iterations = 600_000;
    private const int CodeIterations = 30_000;
    private const int MaxFailedLoginAttempts = 5;
    private const int MaxFailedCodeAttempts = 5;
    private const int LockoutPurgeThreshold = 256;
    private static readonly TimeSpan LockoutDuration = TimeSpan.FromMinutes(5);
    private static readonly TimeSpan LockoutEntryTtl = TimeSpan.FromMinutes(30);
    private static readonly TimeSpan CodeLifetime = TimeSpan.FromMinutes(15);
    private static readonly TimeSpan LoginCodeLifetime = TimeSpan.FromMinutes(10);

    private sealed class AttemptTracker
    {
        public int FailedCount;
        public DateTime? LockedUntilUtc;
        public DateTime LastAttemptUtc = DateTime.UtcNow;
    }

    private sealed class CodeFailureTracker
    {
        public int Count;
        public DateTime LastAttemptUtc = DateTime.UtcNow;
    }

    private readonly ConcurrentDictionary<string, AttemptTracker> _loginLockouts = new(StringComparer.OrdinalIgnoreCase);
    private readonly ConcurrentDictionary<string, CodeFailureTracker> _codeFailureCounts = new(StringComparer.OrdinalIgnoreCase);

    private readonly ITeacherRepository _teachers;
    private readonly IEmailSender _emailSender;

    public TeacherAuthService(ITeacherRepository teachers, IEmailSender? emailSender = null)
    {
        _teachers = teachers;
        _emailSender = emailSender ?? new SmtpEmailSender();
    }

    public async Task<ServiceResult<TeacherVerificationResultDto>> RegisterAsync(string fullName, string email, string password)
    {
        fullName = (fullName ?? string.Empty).Trim();
        email = NormalizeEmail(email);
        password ??= string.Empty;

        if (!IsValidFullName(fullName))
            return ServiceResult<TeacherVerificationResultDto>.Fail("Lütfen geçerli bir ad soyad girin (2–80 karakter).");

        if (!IsValidEmail(email))
            return ServiceResult<TeacherVerificationResultDto>.Fail("Lütfen geçerli bir e-posta adresi girin.");

        if (!IsValidPassword(password))
            return ServiceResult<TeacherVerificationResultDto>.Fail("Şifre 6 ile 128 karakter arasında olmalıdır.");

        var existing = _teachers.GetByEmail(email);
        if (existing != null)
        {
            if (!existing.EmailVerified)
                return await ResendVerificationCodeAsync(email);

            return ServiceResult<TeacherVerificationResultDto>.Fail("Bu e-posta adresi ile zaten kayıtlı bir eğitmen hesabı var.");
        }

        string code = GenerateSixDigitCode();
        DateTime expiresAt = DateTime.UtcNow.Add(CodeLifetime);

        var teacher = new Teacher
        {
            FullName = fullName,
            Email = email,
            PasswordHash = HashSecret(password, Iterations, "v1"),
            EmailVerified = false,
            Role = "Teacher",
            VerificationCodeHash = HashSecret(code, CodeIterations, "c1"),
            VerificationExpiresAtUtc = expiresAt,
            RequireLoginCode = false,
            SecurityStamp = GenerateSecurityStamp(),
            CreatedAtUtc = DateTime.UtcNow
        };

        var created = _teachers.Create(teacher);
        bool sent = await _emailSender.SendSecurityCodeAsync(created.Email, created.FullName, code, EmailCodePurpose.Registration);
        if (!sent)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Doğrulama e-postası gönderilemedi. SMTP ayarlarınızı kontrol edin.");

        return ServiceResult<TeacherVerificationResultDto>.Ok(BuildVerificationDto(created, code));
    }

    public ServiceResult<Teacher> Authenticate(string email, string password, out bool requiresVerification)
    {
        requiresVerification = false;
        email = NormalizeEmail(email);
        password ??= string.Empty;

        if (IsAccountLockedOut(email, out int remainingMinutes))
            return ServiceResult<Teacher>.Fail($"Çok fazla hatalı giriş denemesi. Lütfen {remainingMinutes} dakika sonra tekrar deneyin.");

        var teacher = _teachers.GetByEmail(email);
        if (teacher == null || !VerifySecret(password, teacher.PasswordHash, "v1"))
        {
            RecordFailedLogin(email);
            return ServiceResult<Teacher>.Fail("E-posta veya şifre hatalı.");
        }

        ClearFailedLogin(email);

        if (!teacher.EmailVerified)
        {
            requiresVerification = true;
            return ServiceResult<Teacher>.Fail("E-posta adresiniz henüz doğrulanmamış. Lütfen 6 haneli doğrulama kodunu girin.");
        }

        var now = DateTime.UtcNow;
        _teachers.TouchLastLogin(teacher.Id, now);
        teacher.LastLoginAtUtc = now;

        return ServiceResult<Teacher>.Ok(teacher);
    }

    public async Task<ServiceResult<TeacherLoginStepResultDto>> BeginLoginAsync(string email, string password)
    {
        var auth = Authenticate(email, password, out bool requiresVerification);
        if (requiresVerification)
        {
            return ServiceResult<TeacherLoginStepResultDto>.Ok(new TeacherLoginStepResultDto
            {
                Teacher = new Teacher { Email = NormalizeEmail(email) },
                RequiresEmailVerification = true
            });
        }

        if (!auth.Success || auth.Data == null)
            return ServiceResult<TeacherLoginStepResultDto>.Fail(auth.ErrorMessage ?? "E-posta veya şifre hatalı.");

        var teacher = EnsureSecurityStamp(auth.Data);

        if (!teacher.RequireLoginCode)
        {
            var now = DateTime.UtcNow;
            _teachers.TouchLastLogin(teacher.Id, now);
            teacher.LastLoginAtUtc = now;
            return ServiceResult<TeacherLoginStepResultDto>.Ok(new TeacherLoginStepResultDto
            {
                Teacher = teacher,
                RequiresLoginCode = false
            });
        }

        string code = GenerateSixDigitCode();
        DateTime expiresAt = DateTime.UtcNow.Add(LoginCodeLifetime);
        _teachers.SetLoginCode(teacher.Id, HashSecret(code, CodeIterations, "l1"), expiresAt);

        bool sent = await _emailSender.SendSecurityCodeAsync(teacher.Email, teacher.FullName, code, EmailCodePurpose.Login2Fa);
        if (!sent)
            return ServiceResult<TeacherLoginStepResultDto>.Fail("Giriş doğrulama kodu gönderilemedi. Lütfen daha sonra tekrar deneyin.");

        return ServiceResult<TeacherLoginStepResultDto>.Ok(new TeacherLoginStepResultDto
        {
            Teacher = teacher,
            RequiresLoginCode = true,
            SentViaSmtp = _emailSender.IsSmtpConfigured,
            DevCode = _emailSender.IsSmtpConfigured ? null : code
        });
    }

    public ServiceResult<Teacher> VerifyLoginCode(string email, string code)
    {
        email = NormalizeEmail(email);
        code = (code ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(email) || !SixDigitRegex().IsMatch(code))
            return ServiceResult<Teacher>.Fail("Lütfen geçerli 6 haneli giriş kodunu girin.");

        var teacher = _teachers.GetByEmail(email);
        if (teacher == null || !teacher.EmailVerified)
            return ServiceResult<Teacher>.Fail("Geçerli bir giriş doğrulama kaydı bulunamadı.");

        if (!teacher.LoginCodeExpiresAtUtc.HasValue || teacher.LoginCodeExpiresAtUtc.Value < DateTime.UtcNow)
            return ServiceResult<Teacher>.Fail("Giriş kodunun süresi dolmuş. Lütfen yeni kod isteyin.");

        if (!VerifySecret(code, teacher.LoginCodeHash, "l1"))
        {
            int fails = IncrementCodeFailures($"login:{email}");
            if (fails >= MaxFailedCodeAttempts)
            {
                _teachers.SetLoginCode(teacher.Id, string.Empty, DateTime.UtcNow.AddSeconds(-1));
                ClearCodeFailures($"login:{email}");
                return ServiceResult<Teacher>.Fail("Çok fazla hatalı kod denemesi. Kod iptal edildi, lütfen yeni kod isteyin.");
            }
            return ServiceResult<Teacher>.Fail("Giriş kodu hatalı. Lütfen kontrol edip tekrar deneyin.");
        }

        ClearCodeFailures($"login:{email}");
        teacher = EnsureSecurityStamp(teacher);
        var now = DateTime.UtcNow;
        _teachers.ClearLoginCodeAndTouchLastLogin(teacher.Id, now);
        teacher.LoginCodeHash = string.Empty;
        teacher.LoginCodeExpiresAtUtc = null;
        teacher.LastLoginAtUtc = now;
        return ServiceResult<Teacher>.Ok(teacher);
    }

    public async Task<ServiceResult<TeacherVerificationResultDto>> ResendLoginCodeAsync(string email)
    {
        email = NormalizeEmail(email);
        var teacher = _teachers.GetByEmail(email);
        if (teacher == null || !teacher.EmailVerified)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Bu e-posta adresine ait doğrulanmış hesap bulunamadı.");

        if (!teacher.RequireLoginCode)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Bu hesapta giriş doğrulama kodu kapalı. Doğrudan giriş yapabilirsiniz.");

        string code = GenerateSixDigitCode();
        DateTime expiresAt = DateTime.UtcNow.Add(LoginCodeLifetime);
        _teachers.SetLoginCode(teacher.Id, HashSecret(code, CodeIterations, "l1"), expiresAt);

        bool sent = await _emailSender.SendSecurityCodeAsync(teacher.Email, teacher.FullName, code, EmailCodePurpose.Login2Fa);
        if (!sent)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Giriş kodu gönderilemedi. Lütfen daha sonra tekrar deneyin.");

        return ServiceResult<TeacherVerificationResultDto>.Ok(BuildVerificationDto(teacher, code));
    }

    public ServiceResult<Teacher> VerifyEmail(string email, string code)
    {
        email = NormalizeEmail(email);
        code = (code ?? string.Empty).Trim();

        if (string.IsNullOrWhiteSpace(email) || !SixDigitRegex().IsMatch(code))
            return ServiceResult<Teacher>.Fail("Lütfen geçerli 6 haneli doğrulama kodunu girin.");

        var teacher = _teachers.GetByEmail(email);
        if (teacher == null)
            return ServiceResult<Teacher>.Fail("Doğrulama kaydı bulunamadı.");

        if (teacher.EmailVerified)
            return ServiceResult<Teacher>.Ok(EnsureSecurityStamp(teacher));

        if (!teacher.VerificationExpiresAtUtc.HasValue || teacher.VerificationExpiresAtUtc.Value < DateTime.UtcNow)
            return ServiceResult<Teacher>.Fail("Doğrulama kodunun süresi dolmuş. Lütfen yeni kod isteyin.");

        if (!VerifySecret(code, teacher.VerificationCodeHash, "c1"))
        {
            int fails = IncrementCodeFailures($"verify:{email}");
            if (fails >= MaxFailedCodeAttempts)
            {
                _teachers.SetVerificationCode(teacher.Id, string.Empty, DateTime.UtcNow.AddSeconds(-1));
                ClearCodeFailures($"verify:{email}");
                return ServiceResult<Teacher>.Fail("Çok fazla hatalı kod denemesi. Kod iptal edildi, lütfen yeni kod isteyin.");
            }
            return ServiceResult<Teacher>.Fail("Doğrulama kodu hatalı. Lütfen kontrol edip tekrar deneyin.");
        }

        ClearCodeFailures($"verify:{email}");

        teacher = EnsureSecurityStamp(teacher);
        var now = DateTime.UtcNow;
        _teachers.MarkEmailVerified(teacher.Id);
        _teachers.TouchLastLogin(teacher.Id, now);
        teacher.EmailVerified = true;
        teacher.VerificationCodeHash = string.Empty;
        teacher.VerificationExpiresAtUtc = null;
        teacher.LastLoginAtUtc = now;
        return ServiceResult<Teacher>.Ok(teacher);
    }

    public async Task<ServiceResult<TeacherVerificationResultDto>> ResendVerificationCodeAsync(string email)
    {
        email = NormalizeEmail(email);
        var teacher = _teachers.GetByEmail(email);
        if (teacher == null)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Bu e-posta adresine ait kayıt bulunamadı.");

        if (teacher.EmailVerified)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Bu e-posta adresi zaten doğrulanmış. Doğrudan giriş yapabilirsiniz.");

        string code = GenerateSixDigitCode();
        DateTime expiresAt = DateTime.UtcNow.Add(CodeLifetime);
        _teachers.SetVerificationCode(teacher.Id, HashSecret(code, CodeIterations, "c1"), expiresAt);

        bool sent = await _emailSender.SendSecurityCodeAsync(teacher.Email, teacher.FullName, code, EmailCodePurpose.Registration);
        if (!sent)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Doğrulama e-postası gönderilemedi. Lütfen daha sonra tekrar deneyin.");

        return ServiceResult<TeacherVerificationResultDto>.Ok(BuildVerificationDto(teacher, code));
    }

    public ServiceResult<Teacher> UpdateProfile(int teacherId, string fullName)
    {
        fullName = (fullName ?? string.Empty).Trim();
        if (!IsValidFullName(fullName))
            return ServiceResult<Teacher>.Fail("Ad soyad 2 ile 80 karakter arasında olmalıdır.");

        var teacher = _teachers.GetById(teacherId);
        if (teacher == null)
            return ServiceResult<Teacher>.Fail("Öğretmen hesabı bulunamadı.");

        _teachers.UpdateProfile(teacherId, fullName);
        teacher.FullName = fullName;
        return ServiceResult<Teacher>.Ok(teacher);
    }

    public ServiceResult<bool> ToggleRequireLoginCode(int teacherId, string currentPassword, bool requireLoginCode)
    {
        var teacher = _teachers.GetById(teacherId);
        if (teacher == null)
            return ServiceResult<bool>.Fail("Öğretmen hesabı bulunamadı.");

        if (!VerifySecret(currentPassword ?? string.Empty, teacher.PasswordHash, "v1"))
            return ServiceResult<bool>.Fail("Güvenlik ayarını değiştirmek için mevcut şifrenizi doğru girmelisiniz.");

        _teachers.UpdateRequireLoginCode(teacherId, requireLoginCode);
        return ServiceResult<bool>.Ok(requireLoginCode);
    }

    public ServiceResult<Teacher> ChangePassword(int teacherId, string currentPassword, string newPassword)
    {
        var teacher = _teachers.GetById(teacherId);
        if (teacher == null)
            return ServiceResult<Teacher>.Fail("Öğretmen hesabı bulunamadı.");

        if (!VerifySecret(currentPassword ?? string.Empty, teacher.PasswordHash, "v1"))
            return ServiceResult<Teacher>.Fail("Mevcut şifreniz hatalı.");

        newPassword ??= string.Empty;
        if (!IsValidPassword(newPassword))
            return ServiceResult<Teacher>.Fail("Yeni şifre 6 ile 128 karakter arasında olmalıdır.");

        if (VerifySecret(newPassword, teacher.PasswordHash, "v1"))
            return ServiceResult<Teacher>.Fail("Yeni şifre mevcut şifrenizle aynı olamaz.");

        string newHash = HashSecret(newPassword, Iterations, "v1");
        string newStamp = GenerateSecurityStamp();
        _teachers.UpdatePasswordAndRotateStamp(teacherId, newHash, newStamp);
        teacher.PasswordHash = newHash;
        teacher.SecurityStamp = newStamp;
        return ServiceResult<Teacher>.Ok(teacher);
    }

    public async Task<ServiceResult<TeacherVerificationResultDto>> RequestEmailChangeAsync(int teacherId, string currentPassword, string newEmail)
    {
        var teacher = _teachers.GetById(teacherId);
        if (teacher == null)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Öğretmen hesabı bulunamadı.");

        if (!VerifySecret(currentPassword ?? string.Empty, teacher.PasswordHash, "v1"))
            return ServiceResult<TeacherVerificationResultDto>.Fail("E-posta değişikliği için mevcut şifrenizi doğru girmelisiniz.");

        newEmail = NormalizeEmail(newEmail);
        if (!IsValidEmail(newEmail))
            return ServiceResult<TeacherVerificationResultDto>.Fail("Lütfen geçerli bir yeni e-posta adresi girin.");

        if (string.Equals(teacher.Email, newEmail, StringComparison.OrdinalIgnoreCase))
            return ServiceResult<TeacherVerificationResultDto>.Fail("Yeni e-posta adresi mevcut adresinizle aynı.");

        var existing = _teachers.GetByEmail(newEmail);
        if (existing != null && existing.Id != teacherId)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Bu e-posta adresi başka bir hesap tarafından kullanılıyor.");

        string code = GenerateSixDigitCode();
        DateTime expiresAt = DateTime.UtcNow.Add(CodeLifetime);
        _teachers.SetPendingEmail(teacherId, newEmail, HashSecret(code, CodeIterations, "e1"), expiresAt);
        teacher.PendingEmail = newEmail;

        bool sent = await _emailSender.SendSecurityCodeAsync(newEmail, teacher.FullName, code, EmailCodePurpose.EmailChange);
        if (!sent)
            return ServiceResult<TeacherVerificationResultDto>.Fail("Yeni e-posta adresine doğrulama kodu gönderilemedi.");

        return ServiceResult<TeacherVerificationResultDto>.Ok(BuildVerificationDto(teacher, code));
    }

    public ServiceResult<Teacher> ConfirmEmailChange(int teacherId, string code)
    {
        code = (code ?? string.Empty).Trim();
        if (!SixDigitRegex().IsMatch(code))
            return ServiceResult<Teacher>.Fail("Lütfen 6 haneli doğrulama kodunu girin.");

        var teacher = _teachers.GetById(teacherId);
        if (teacher == null || string.IsNullOrWhiteSpace(teacher.PendingEmail))
            return ServiceResult<Teacher>.Fail("Onay bekleyen bir e-posta değişikliği bulunamadı.");

        if (!teacher.PendingEmailExpiresAtUtc.HasValue || teacher.PendingEmailExpiresAtUtc.Value < DateTime.UtcNow)
            return ServiceResult<Teacher>.Fail("Doğrulama kodunun süresi dolmuş. Lütfen tekrar e-posta değişikliği başlatın.");

        if (!VerifySecret(code, teacher.PendingEmailCodeHash, "e1"))
        {
            int fails = IncrementCodeFailures($"email:{teacherId}");
            if (fails >= MaxFailedCodeAttempts)
            {
                _teachers.ClearPendingEmail(teacherId);
                ClearCodeFailures($"email:{teacherId}");
                return ServiceResult<Teacher>.Fail("Çok fazla hatalı kod denemesi. E-posta değişikliği iptal edildi, lütfen yeniden başlatın.");
            }
            return ServiceResult<Teacher>.Fail("Doğrulama kodu hatalı.");
        }

        ClearCodeFailures($"email:{teacherId}");

        var existing = _teachers.GetByEmail(teacher.PendingEmail);
        if (existing != null && existing.Id != teacherId)
            return ServiceResult<Teacher>.Fail("Bu e-posta adresi başka bir hesap tarafından kullanılıyor.");

        string newStamp = GenerateSecurityStamp();
        string confirmedEmail = teacher.PendingEmail;
        _teachers.ConfirmPendingEmail(teacherId, confirmedEmail, newStamp);
        teacher.Email = confirmedEmail;
        teacher.PendingEmail = string.Empty;
        teacher.PendingEmailCodeHash = string.Empty;
        teacher.PendingEmailExpiresAtUtc = null;
        teacher.SecurityStamp = newStamp;
        return ServiceResult<Teacher>.Ok(teacher);
    }

    public void CancelPendingEmailChange(int teacherId) => _teachers.ClearPendingEmail(teacherId);

    public ServiceResult<string> SignOutAllDevices(int teacherId)
    {
        var teacher = _teachers.GetById(teacherId);
        if (teacher == null)
            return ServiceResult<string>.Fail("Öğretmen hesabı bulunamadı.");

        string newStamp = GenerateSecurityStamp();
        _teachers.RotateSecurityStamp(teacherId, newStamp);
        return ServiceResult<string>.Ok(newStamp);
    }

    public ServiceResult<bool> DeleteAccount(int teacherId, string currentPassword)
    {
        var teacher = _teachers.GetById(teacherId);
        if (teacher == null)
            return ServiceResult<bool>.Fail("Öğretmen hesabı bulunamadı.");

        if (!VerifySecret(currentPassword ?? string.Empty, teacher.PasswordHash, "v1"))
            return ServiceResult<bool>.Fail("Hesabı kalıcı olarak silmek için mevcut şifrenizi doğru girmelisiniz.");

        bool deleted = _teachers.Delete(teacherId);
        return deleted
            ? ServiceResult<bool>.Ok(true)
            : ServiceResult<bool>.Fail("Hesap silinemedi.");
    }

    public async Task<ServiceResult<TeacherVerificationResultDto?>> RequestPasswordResetAsync(string email)
    {
        email = NormalizeEmail(email);
        if (!IsValidEmail(email))
            return ServiceResult<TeacherVerificationResultDto?>.Fail("Lütfen geçerli bir e-posta adresi girin.");

        var teacher = _teachers.GetByEmail(email);
        if (teacher == null || !teacher.EmailVerified)
        {
            // Do not leak whether email is registered
            return ServiceResult<TeacherVerificationResultDto?>.Ok(null);
        }

        string code = GenerateSixDigitCode();
        DateTime expiresAt = DateTime.UtcNow.Add(CodeLifetime);
        _teachers.SetResetCode(teacher.Id, HashSecret(code, CodeIterations, "r1"), expiresAt);

        bool sent = await _emailSender.SendSecurityCodeAsync(teacher.Email, teacher.FullName, code, EmailCodePurpose.PasswordReset);
        if (!sent)
            return ServiceResult<TeacherVerificationResultDto?>.Fail("Sıfırlama kodu gönderilemedi. Lütfen daha sonra tekrar deneyin.");

        return ServiceResult<TeacherVerificationResultDto?>.Ok(BuildVerificationDto(teacher, code));
    }

    public ServiceResult<bool> CompletePasswordReset(string email, string code, string newPassword)
    {
        email = NormalizeEmail(email);
        code = (code ?? string.Empty).Trim();
        newPassword ??= string.Empty;

        if (!IsValidEmail(email) || !SixDigitRegex().IsMatch(code))
            return ServiceResult<bool>.Fail("Lütfen geçerli e-posta ve 6 haneli sıfırlama kodunu girin.");

        if (!IsValidPassword(newPassword))
            return ServiceResult<bool>.Fail("Yeni şifre 6 ile 128 karakter arasında olmalıdır.");

        var teacher = _teachers.GetByEmail(email);
        if (teacher == null || !teacher.EmailVerified)
            return ServiceResult<bool>.Fail("Şifre sıfırlama kodu geçersiz veya süresi dolmuş.");

        if (!teacher.ResetCodeExpiresAtUtc.HasValue || teacher.ResetCodeExpiresAtUtc.Value < DateTime.UtcNow)
            return ServiceResult<bool>.Fail("Şifre sıfırlama kodunun süresi dolmuş. Lütfen yeni kod isteyin.");

        if (!VerifySecret(code, teacher.ResetCodeHash, "r1"))
        {
            int fails = IncrementCodeFailures($"reset:{email}");
            if (fails >= MaxFailedCodeAttempts)
            {
                _teachers.SetResetCode(teacher.Id, string.Empty, DateTime.UtcNow.AddSeconds(-1));
                ClearCodeFailures($"reset:{email}");
                return ServiceResult<bool>.Fail("Çok fazla hatalı kod denemesi. Kod iptal edildi, lütfen yeni sıfırlama kodu isteyin.");
            }
            return ServiceResult<bool>.Fail("Şifre sıfırlama kodu hatalı.");
        }

        ClearCodeFailures($"reset:{email}");

        string newHash = HashSecret(newPassword, Iterations, "v1");
        string newStamp = GenerateSecurityStamp();
        _teachers.CompletePasswordReset(teacher.Id, newHash, newStamp);
        return ServiceResult<bool>.Ok(true);
    }

    public Teacher EnsureVerifiedTeacher(
        string fullName,
        string email,
        string password,
        bool requireLoginCode = false,
        string role = "Teacher",
        bool syncPasswordAndRole = false)
    {
        email = NormalizeEmail(email);
        string normalizedRole = string.IsNullOrWhiteSpace(role) ? "Teacher" : role.Trim();
        var existing = _teachers.GetByEmail(email);
        if (existing != null)
        {
            if (syncPasswordAndRole)
            {
                if (!string.Equals(existing.Role, normalizedRole, StringComparison.Ordinal))
                {
                    _teachers.UpdateRole(existing.Id, normalizedRole);
                    existing.Role = normalizedRole;
                }

                if (!string.IsNullOrWhiteSpace(password) && !VerifySecret(password, existing.PasswordHash, "v1"))
                {
                    string newHash = HashSecret(password, Iterations, "v1");
                    string newStamp = GenerateSecurityStamp();
                    _teachers.UpdatePasswordAndRotateStamp(existing.Id, newHash, newStamp);
                    existing.PasswordHash = newHash;
                    existing.SecurityStamp = newStamp;
                }
            }
            return existing;
        }

        if (string.IsNullOrWhiteSpace(password))
            throw new ArgumentException("Password cannot be empty when creating a verified account.", nameof(password));

        var teacher = new Teacher
        {
            FullName = fullName.Trim(),
            Email = email,
            PasswordHash = HashSecret(password, Iterations, "v1"),
            EmailVerified = true,
            Role = normalizedRole,
            RequireLoginCode = requireLoginCode,
            SecurityStamp = GenerateSecurityStamp(),
            CreatedAtUtc = DateTime.UtcNow
        };
        return _teachers.Create(teacher);
    }

    private bool IsAccountLockedOut(string email, out int remainingMinutes)
    {
        remainingMinutes = 0;
        if (string.IsNullOrWhiteSpace(email)) return false;
        if (!_loginLockouts.TryGetValue(email, out var state)) return false;
        bool shouldRemove = false;
        lock (state)
        {
            DateTime now = DateTime.UtcNow;
            if (state.LockedUntilUtc.HasValue && state.LockedUntilUtc.Value > now)
            {
                remainingMinutes = Math.Max(1, (int)Math.Ceiling((state.LockedUntilUtc.Value - now).TotalMinutes));
                return true;
            }
            if (state.LockedUntilUtc.HasValue || now - state.LastAttemptUtc > LockoutEntryTtl)
            {
                state.FailedCount = 0;
                state.LockedUntilUtc = null;
                shouldRemove = true;
            }
        }
        if (shouldRemove)
        {
            _loginLockouts.TryRemove(email, out _);
        }
        return false;
    }

    private void RecordFailedLogin(string email)
    {
        if (string.IsNullOrWhiteSpace(email)) return;
        if (_loginLockouts.Count >= LockoutPurgeThreshold)
        {
            PurgeExpiredLockouts();
        }
        var state = _loginLockouts.GetOrAdd(email, _ => new AttemptTracker());
        lock (state)
        {
            DateTime now = DateTime.UtcNow;
            if (now - state.LastAttemptUtc > LockoutEntryTtl)
            {
                state.FailedCount = 0;
                state.LockedUntilUtc = null;
            }
            state.LastAttemptUtc = now;
            state.FailedCount++;
            if (state.FailedCount >= MaxFailedLoginAttempts)
            {
                state.LockedUntilUtc = now.Add(LockoutDuration);
            }
        }
    }

    private void PurgeExpiredLockouts()
    {
        DateTime now = DateTime.UtcNow;
        foreach (var pair in _loginLockouts)
        {
            bool expired;
            lock (pair.Value)
            {
                expired = (!pair.Value.LockedUntilUtc.HasValue || pair.Value.LockedUntilUtc.Value <= now)
                          && (now - pair.Value.LastAttemptUtc > LockoutEntryTtl);
            }
            if (expired)
            {
                _loginLockouts.TryRemove(pair.Key, out _);
            }
        }
    }

    private void ClearFailedLogin(string email)
    {
        if (!string.IsNullOrWhiteSpace(email))
            _loginLockouts.TryRemove(email, out _);
    }

    private int IncrementCodeFailures(string key)
    {
        if (_codeFailureCounts.Count >= LockoutPurgeThreshold)
        {
            PurgeExpiredCodeFailures();
        }
        var tracker = _codeFailureCounts.GetOrAdd(key, _ => new CodeFailureTracker());
        lock (tracker)
        {
            DateTime now = DateTime.UtcNow;
            if (now - tracker.LastAttemptUtc > LockoutEntryTtl)
            {
                tracker.Count = 0;
            }
            tracker.LastAttemptUtc = now;
            tracker.Count++;
            return tracker.Count;
        }
    }

    private void PurgeExpiredCodeFailures()
    {
        DateTime now = DateTime.UtcNow;
        foreach (var pair in _codeFailureCounts)
        {
            bool expired;
            lock (pair.Value)
            {
                expired = now - pair.Value.LastAttemptUtc > LockoutEntryTtl;
            }
            if (expired)
            {
                _codeFailureCounts.TryRemove(pair.Key, out _);
            }
        }
    }

    private void ClearCodeFailures(string key) =>
        _codeFailureCounts.TryRemove(key, out _);

    public Teacher? GetById(int teacherId) => _teachers.GetById(teacherId);

    private Teacher EnsureSecurityStamp(Teacher teacher)
    {
        if (!string.IsNullOrWhiteSpace(teacher.SecurityStamp)) return teacher;
        string stamp = GenerateSecurityStamp();
        _teachers.RotateSecurityStamp(teacher.Id, stamp);
        teacher.SecurityStamp = stamp;
        return teacher;
    }

    private TeacherVerificationResultDto BuildVerificationDto(Teacher teacher, string code) => new()
    {
        Teacher = teacher,
        SentViaSmtp = _emailSender.IsSmtpConfigured,
        DevVerificationCode = _emailSender.IsSmtpConfigured ? null : code
    };

    private static string NormalizeEmail(string? email) => (email ?? string.Empty).Trim().ToLowerInvariant();
    private static bool IsValidFullName(string fullName) => fullName.Length >= 2 && fullName.Length <= 80;
    private static bool IsValidEmail(string email) => !string.IsNullOrWhiteSpace(email) && email.Contains('@') && email.Length <= 120;
    private static bool IsValidPassword(string password) => password.Length >= 6 && password.Length <= 128;

    private static string GenerateSixDigitCode() =>
        RandomNumberGenerator.GetInt32(100_000, 1_000_000).ToString();

    private static string GenerateSecurityStamp() =>
        Convert.ToHexString(RandomNumberGenerator.GetBytes(16));

    private static string HashSecret(string secret, int iterations, string prefix)
    {
        byte[] salt = RandomNumberGenerator.GetBytes(SaltSize);
        byte[] key = Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, KeySize);
        return $"{prefix}.{iterations}.{Convert.ToBase64String(salt)}.{Convert.ToBase64String(key)}";
    }

    private static bool VerifySecret(string secret, string storedHash, string expectedPrefix)
    {
        if (string.IsNullOrWhiteSpace(storedHash)) return false;
        var parts = storedHash.Split('.');
        if (parts.Length != 4 || parts[0] != expectedPrefix) return false;
        if (!int.TryParse(parts[1], out int iterations) || iterations < 10_000) return false;

        try
        {
            byte[] salt = Convert.FromBase64String(parts[2]);
            byte[] expectedKey = Convert.FromBase64String(parts[3]);
            byte[] actualKey = Rfc2898DeriveBytes.Pbkdf2(secret, salt, iterations, HashAlgorithmName.SHA256, expectedKey.Length);
            return CryptographicOperations.FixedTimeEquals(actualKey, expectedKey);
        }
        catch
        {
            return false;
        }
    }

    [GeneratedRegex(@"^\d{6}$", RegexOptions.CultureInvariant)]
    private static partial Regex SixDigitRegex();
}
