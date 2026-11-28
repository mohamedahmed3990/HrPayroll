using Microsoft.AspNetCore.Identity;
using Microsoft.Extensions.Localization;

namespace HrPayroll.Web.Security;

/// <summary>
/// ASP.NET Identity's messages (password rules, duplicate emails...) in the user's language. The error CODES stay as
/// they are, only the text comes from the resource files (keys "Id.&lt;Name&gt;").
/// </summary>
public class LocalizedIdentityErrorDescriber : IdentityErrorDescriber
{
    private readonly IStringLocalizer<SharedResource> _t;
    public LocalizedIdentityErrorDescriber(IStringLocalizer<SharedResource> t) => _t = t;

    private IdentityError Error(IdentityError original, string key, params object[] args) =>
        new() { Code = original.Code, Description = args.Length == 0 ? _t[key].Value : _t[key, args].Value };

    public override IdentityError DefaultError() => Error(base.DefaultError(), "Id.DefaultError");
    public override IdentityError ConcurrencyFailure() => Error(base.ConcurrencyFailure(), "Id.ConcurrencyFailure");
    public override IdentityError PasswordMismatch() => Error(base.PasswordMismatch(), "Id.PasswordMismatch");
    public override IdentityError InvalidUserName(string? userName) => Error(base.InvalidUserName(userName), "Id.InvalidUserName", userName ?? "");
    public override IdentityError InvalidEmail(string? email) => Error(base.InvalidEmail(email), "Id.InvalidEmail", email ?? "");
    public override IdentityError DuplicateUserName(string userName) => Error(base.DuplicateUserName(userName), "Id.DuplicateUserName", userName);
    public override IdentityError DuplicateEmail(string email) => Error(base.DuplicateEmail(email), "Id.DuplicateEmail", email);
    public override IdentityError PasswordTooShort(int length) => Error(base.PasswordTooShort(length), "Id.PasswordTooShort", length);
    public override IdentityError PasswordRequiresUniqueChars(int uniqueChars) => Error(base.PasswordRequiresUniqueChars(uniqueChars), "Id.PasswordRequiresUniqueChars", uniqueChars);
    public override IdentityError PasswordRequiresNonAlphanumeric() => Error(base.PasswordRequiresNonAlphanumeric(), "Id.PasswordRequiresNonAlphanumeric");
    public override IdentityError PasswordRequiresDigit() => Error(base.PasswordRequiresDigit(), "Id.PasswordRequiresDigit");
    public override IdentityError PasswordRequiresLower() => Error(base.PasswordRequiresLower(), "Id.PasswordRequiresLower");
    public override IdentityError PasswordRequiresUpper() => Error(base.PasswordRequiresUpper(), "Id.PasswordRequiresUpper");
}
