namespace TransBook.Models;

internal sealed class AppConfig
{
    public string Hotkey { get; set; } = "Ctrl+Q";
    public string BaiduAppId { get; set; } = string.Empty;
    public string BaiduAppKey { get; set; } = string.Empty;
    public string BaiduApiKey { get; set; } = string.Empty;
    public string TranslationEngine { get; set; } = "baidu";
    public string PackyEndpoint { get; set; } = "https://slb-v1.api.fan";
    public string PackyApiKey { get; set; } = string.Empty;
    public string PackyModel { get; set; } = "gpt-6.1-terra";
    public string DeepSeekApiKey { get; set; } = string.Empty;
    public string DeepSeekModel { get; set; } = "deepseek-flash";
    public string DefaultCategory { get; set; } = "通用词组";
    public string LastSelectedCategory { get; set; } = "通用词组";
    public bool AutoStart { get; set; } = true;
    public bool HideOnLostFocus { get; set; } = true;
}
