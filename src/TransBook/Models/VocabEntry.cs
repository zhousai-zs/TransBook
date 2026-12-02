namespace TransBook.Models;

internal sealed class VocabEntry
{
    public string Word { get; set; } = string.Empty;
    public string Meaning { get; set; } = string.Empty;
    public string Category { get; set; } = string.Empty;
    public DateTimeOffset Created { get; set; }
    public DateTimeOffset LastSeen { get; set; }
    public int Hits { get; set; }
    public string Type { get; set; } = "word";
}
