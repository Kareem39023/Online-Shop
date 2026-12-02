namespace MyForm.Helpers;

/// <summary>An expected input error with a localization key and the field that needs correction.</summary>
public sealed class FieldValidationException(string field, string message) : InvalidOperationException(message)
{
    public string Field { get; } = field;
}
