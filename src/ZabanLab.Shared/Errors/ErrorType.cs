namespace ZabanLab.Shared.Errors;

/// <summary>
/// Stable error categories. The API maps every category to one HTTP status code.
/// </summary>
public enum ErrorType
{
    None = 0,
    Validation = 1,
    NotFound = 2,
    Conflict = 3,
    Unauthorized = 4,
    Forbidden = 5,
    Unavailable = 6,
    Unexpected = 7
}
