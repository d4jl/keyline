namespace AutoClicker.Core.Models;

public sealed record ValidationIssue(
    string Field,
    string Message,
    ValidationSeverity Severity = ValidationSeverity.Error);

public sealed class ValidationResult
{
    public static ValidationResult Success { get; } = new(Array.Empty<ValidationIssue>());

    public ValidationResult(IEnumerable<ValidationIssue> issues)
    {
        Issues = issues.ToList();
    }

    public IReadOnlyList<ValidationIssue> Issues { get; }

    public bool IsValid => Issues.All(i => i.Severity != ValidationSeverity.Error);

    public IEnumerable<ValidationIssue> Errors => Issues.Where(i => i.Severity == ValidationSeverity.Error);

    public IEnumerable<ValidationIssue> Warnings => Issues.Where(i => i.Severity == ValidationSeverity.Warning);

    public string ErrorSummary => string.Join(" ", Errors.Select(e => e.Message));

    public string Summary => string.Join(" ", Issues.Select(i => i.Message));

    public static ValidationResult From(params ValidationIssue[] issues) => new(issues);

    public static ValidationResult Error(string field, string message) =>
        new(new[] { new ValidationIssue(field, message) });

    public static ValidationResult Warning(string field, string message) =>
        new(new[] { new ValidationIssue(field, message, ValidationSeverity.Warning) });
}
