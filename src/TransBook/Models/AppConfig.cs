namespace TransBook.Models;

internal sealed class AppConfig
{
    public string Hotkey { get; set; } = "Ctrl+Q";
    public string BaiduAppId { get; set; } = string.Empty;
    public string BaiduAppKey { get; set; } = string.Empty;
    public string BaiduApiKey { get; set; } = string.Empty;
    public string DefaultCategory { get; set; } = "通用词组";
    public string LastSelectedCategory { get; set; } = "通用词组";
    public bool AutoStart { get; set; } = true;
    public bool HideOnLostFocus { get; set; } = true;
}
