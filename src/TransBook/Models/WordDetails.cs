namespace TransBook.Models;

internal sealed class WordDetails
{
    public string Word { get; set; } = string.Empty;
    public string Phonetic { get; set; } = string.Empty;
    public string DirectGloss { get; set; } = string.Empty;
    public string Usage { get; set; } = string.Empty;
    public string AudioUrl { get; set; } = string.Empty;
    public List<PartOfSpeechGroup> Groups { get; set; } = new();
}

internal sealed class PartOfSpeechGroup
{
    public string PartOfSpeech { get; set; } = string.Empty;
    public List<Sense> Senses { get; set; } = new();
}

internal sealed class Sense
{
    public string DefinitionEn { get; set; } = string.Empty;
    public string DefinitionZh { get; set; } = string.Empty;
    public string ExampleEn { get; set; } = string.Empty;
    public string ExampleZh { get; set; } = string.Empty;
}
