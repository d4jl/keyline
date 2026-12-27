namespace AutoClicker.Core.Persistence;

public sealed class DataStoreException : Exception
{
    public DataStoreException(string message, string? filePath = null, Exception? innerException = null)
        : base(message, innerException)
    {
        FilePath = filePath;
    }

    public string? FilePath { get; }
}
