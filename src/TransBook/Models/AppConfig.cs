namespace TransBook.Models;

internal sealed class AppConfig
{
    public string Hotkey { get; set; } = "Ctrl+Q";
    public string BaiduAppId { get; set; } = string.Empty;
    public string BaiduAppKey { get; set; } = string.Empty;
    public string BaiduApiKey { get; set; } = string.Empty;
    public string TranslationEngine { get; set; } = "baidu";
    public string PackyEndpoint { get; set; } = Endpoints.PackyDefault;
    public string PackyApiKey { get; set; } = string.Empty;
    public string PackyModel { get; set; } = "gpt-6.1-terra";
    public string DeepSeekApiKey { get; set; } = string.Empty;
    public string DeepSeekModel { get; set; } = "deepseek-flash";
    public string DefaultCategory { get; set; } = "通用词组";
    public string LastSelectedCategory { get; set; } = "通用词组";
    public bool AutoStart { get; set; } = true;
    public bool HideOnLostFocus { get; set; } = true;

    /// <summary>单词优先查内置离线词典，不消耗在线额度；未命中再走引擎。</summary>
    public bool PreferOfflineDictionary { get; set; }

    /// <summary>主窗口上次的位置和尺寸；0 表示尚未记录，使用默认居中。</summary>
    public double WindowLeft { get; set; }
    public double WindowTop { get; set; }
    public double WindowWidth { get; set; }
    public double WindowHeight { get; set; }

    /// <summary>复制一份配置，供“测试连接”等场景在不影响已保存配置的前提下试跑。</summary>
    internal AppConfig Clone()
    {
        return (AppConfig)MemberwiseClone();
    }
}
