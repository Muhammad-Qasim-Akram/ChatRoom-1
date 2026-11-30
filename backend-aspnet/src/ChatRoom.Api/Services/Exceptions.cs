namespace ChatRoom.Api.Services;

// Small exception types that the exception-handling middleware translates into
// the same JSON error shapes DRF produced (400 {field:[msg]} / 401 {detail}).

public class ValidationException : Exception
{
    public IDictionary<string, string[]> Errors { get; }

    public ValidationException(IDictionary<string, string[]> errors)
    {
        Errors = errors;
    }
}

public class UnauthorizedException : Exception
{
    public UnauthorizedException(string detail) : base(detail) { }
}