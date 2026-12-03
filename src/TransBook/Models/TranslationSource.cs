namespace TransBook.Models;

/// <summary>一次翻译请求的来源。Auto 表示按设置决定，其余为本次显式指定的源。</summary>
public enum TranslationSource
{
    Auto,
    Offline,
    Baidu,
    PackyApi,
    DeepSeek
}
