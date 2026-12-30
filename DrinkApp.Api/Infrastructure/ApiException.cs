namespace DrinkApp.Api.Infrastructure;

// Throw this anywhere to send { "error": message } with the given status code.
public class ApiException : Exception
{
    public int Status { get; }
    public ApiException(int status, string message) : base(message) { Status = status; }

    public static ApiException BadRequest(string m) => new(400, m);
    public static ApiException NotFound(string m) => new(404, m);
    public static ApiException Conflict(string m) => new(409, m);
}
