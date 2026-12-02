namespace TransBook.Models;

/// <summary>对外服务的默认地址，避免同一个字符串散落在配置、设置页和 XAML 中。</summary>
internal static class Endpoints
{
    internal const string PackyDefault = "https://slb-v1.api.fan";
    internal const string PackyGlobal = "https://api.packycode.com";
    internal const string PackyOptimized = "https://slb-v1.api.fan";
    internal const string DeepSeekDefault = "https://api.deepseek.com";
    internal const string DictionaryDefault = "https://api.dictionaryapi.dev/api/v2/entries/en/";
}
