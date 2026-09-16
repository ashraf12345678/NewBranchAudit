namespace BranchAudit.Application.Common.Exceptions;

public class ValidationAppException : Exception
{
    public IDictionary<string, string[]> Errors { get; }

    public ValidationAppException()
        : base("One or more validation failures occurred.")
    {
        Errors = new Dictionary<string, string[]>();
    }

    public ValidationAppException(IDictionary<string, string[]> errors) : this()
    {
        Errors = errors;
    }

    public ValidationAppException(string propertyName, string errorMessage) : this()
    {
        Errors = new Dictionary<string, string[]> { { propertyName, new[] { errorMessage } } };
    }
}
