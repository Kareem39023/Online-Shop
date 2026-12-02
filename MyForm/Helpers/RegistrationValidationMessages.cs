namespace MyForm.Helpers;

/// <summary>Stable localization keys shared by registration service validation and the WinForms form.</summary>
public static class RegistrationValidationMessages
{
    public const string Password = "Password must be 8–128 characters and include at least one letter and one number.";
    public const string DuplicateEmail = "This email is already registered. Please log in or use another email address.";
    public const string PasswordMismatch = "The passwords do not match.";
    public const string GenericFailure = "Registration could not be completed. Please review your details and try again.";
}
