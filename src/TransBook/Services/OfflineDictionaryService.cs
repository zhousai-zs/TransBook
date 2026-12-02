using System.Buffers.Binary;
using System.IO;
using System.Reflection;
using System.Text;
using System.Text.RegularExpressions;
using TransBook.Models;

namespace TransBook.Services;

/// <summary>
/// 内置离线英汉词典：数据由 <c>tools/build-dict.py</c> 从 ECDICT 编译成紧凑二进制后内嵌进程序集。
/// 首次查询时懒加载（约 4MB），断网或在线引擎失败时兜底，也可以设为优先使用。
/// </summary>
internal sealed class OfflineDictionaryService
{
    private const string ResourceSuffix = "ecdict.bin";
    private const uint ExpectedVersion = 1;

    /// <summary>ECDICT 的词性前缀，长的放前面，避免 a. 抢先匹配 ad.。</summary>
    private static readonly Regex PartOfSpeechPattern = new(
        @"^(ad|adv|adj|abbr|interj|prep|conj|pron|art|num|aux|n|v|vt|vi|a|int|pl)\.\s*(.+)$",
        RegexOptions.Compiled | RegexOptions.CultureInvariant);

    private readonly object _gate = new();
    private byte[]? _buffer;
    private int[]? _offsets;
    private int _dataStart;
    private int _count;
    private bool _loadAttempted;

    /// <summary>词条数；未加载时触发一次加载。数据缺失返回 0。</summary>
    internal int Count
    {
        get
        {
            EnsureLoaded();
            return _count;
        }
    }

    internal bool IsAvailable => Count > 0;

    /// <summary>查词。命中返回完整词典结构，未命中返回 null。</summary>
    internal WordDetails? Lookup(string? word)
    {
        var key = Normalize(word);
        if (key.Length == 0)
        {
            return null;
        }

        EnsureLoaded();
        var buffer = _buffer;
        var offsets = _offsets;
        if (buffer is null || offsets is null || _count == 0)
        {
            return null;
        }

        var target = Encoding.ASCII.GetBytes(key);
        var low = 0;
        var high = _count - 1;
        while (low <= high)
        {
            var mid = low + ((high - low) / 2);
            var comparison = ReadWord(buffer, offsets, mid).SequenceCompareTo(target);
            if (comparison == 0)
            {
                return BuildDetails(buffer, offsets, mid, key);
            }

            if (comparison < 0)
            {
                low = mid + 1;
            }
            else
            {
                high = mid - 1;
            }
        }

        return null;
    }

    private void EnsureLoaded()
    {
        lock (_gate)
        {
            if (_loadAttempted)
            {
                return;
            }

            _loadAttempted = true;
            try
            {
                var assembly = Assembly.GetExecutingAssembly();
                var name = assembly.GetManifestResourceNames()
                    .FirstOrDefault(item => item.EndsWith(ResourceSuffix, StringComparison.OrdinalIgnoreCase));
                if (name is null)
                {
                    LogService.Info("未找到内置词典资源，离线查询不可用。");
                    return;
                }

                using var stream = assembly.GetManifestResourceStream(name);
                if (stream is null)
                {
                    return;
                }

                using var memory = new MemoryStream((int)stream.Length);
                stream.CopyTo(memory);
                var data = memory.ToArray();

                if (data.Length < 16 || data[0] != (byte)'T' || data[1] != (byte)'B' || data[2] != (byte)'D' || data[3] != (byte)'1')
                {
                    LogService.Error("内置词典格式不正确，离线查询不可用。");
                    return;
                }

                var version = BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(4));
                var count = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(8));
                var indexOffset = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(12));
                if (version != ExpectedVersion || count <= 0 || indexOffset != 16)
                {
                    LogService.Error($"内置词典版本不匹配（version={version}）。");
                    return;
                }

                var indexBytes = (count + 1) * 4;
                if (data.Length < indexOffset + indexBytes)
                {
                    return;
                }

                var offsets = new int[count + 1];
                for (var i = 0; i <= count; i++)
                {
                    offsets[i] = (int)BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(indexOffset + (i * 4)));
                }

                _buffer = data;
                _offsets = offsets;
                _dataStart = indexOffset + indexBytes;
                _count = count;
                LogService.Info($"内置离线词典已加载：{count} 个词条。");
            }
            catch (Exception ex)
            {
                LogService.Error("加载内置词典失败，离线查询不可用。", ex);
            }
        }
    }

    private ReadOnlySpan<byte> ReadWord(byte[] buffer, int[] offsets, int index)
    {
        var position = _dataStart + offsets[index];
        var length = buffer[position];
        return buffer.AsSpan(position + 1, length);
    }

    private WordDetails BuildDetails(byte[] buffer, int[] offsets, int index, string key)
    {
        var position = _dataStart + offsets[index];
        var wordLength = buffer[position];
        var word = Encoding.ASCII.GetString(buffer, position + 1, wordLength);
        position += 1 + wordLength;

        var phoneticLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(position));
        position += 2;
        var phonetic = Encoding.UTF8.GetString(buffer, position, phoneticLength);
        position += phoneticLength;

        var translationLength = BinaryPrimitives.ReadUInt16LittleEndian(buffer.AsSpan(position));
        position += 2;
        var translation = Encoding.UTF8.GetString(buffer, position, translationLength);

        var details = BuildWordDetails(word, phonetic, translation);
        if (details.Word.Length == 0)
        {
            details.Word = key;
        }

        return details;
    }

    /// <summary>把 ECDICT 的多行译文解析成词性分组的词典结构。</summary>
    internal static WordDetails BuildWordDetails(string word, string phonetic, string translation)
    {
        var details = new WordDetails
        {
            Word = word,
            Phonetic = phonetic
        };

        // 早期生成的词典把换行存成了字面量 \n，这里做一次归一化，旧数据也能正确分行。
        translation = translation
            .Replace("\\r\\n", "\n", StringComparison.Ordinal)
            .Replace("\\n", "\n", StringComparison.Ordinal)
            .Replace("\\r", "\n", StringComparison.Ordinal);

        foreach (var rawLine in translation.Split('\n'))
        {
            var line = rawLine.Trim();
            if (line.Length == 0 || line.StartsWith('['))
            {
                // [医]、[计] 等标注行与前面的通用释义重复，直接跳过。
                continue;
            }

            var match = PartOfSpeechPattern.Match(line);
            if (!match.Success)
            {
                if (details.DirectGloss.Length == 0)
                {
                    details.DirectGloss = line.TrimEnd('；', ';', '。');
                }
                else
                {
                    AddSense(details, "其他", line);
                }

                continue;
            }

            AddSense(details, NormalizePartOfSpeech(match.Groups[1].Value), match.Groups[2].Value.Trim());
        }

        if (details.DirectGloss.Length == 0 && details.Groups.Count > 0)
        {
            details.DirectGloss = details.Groups[0].Senses[0].DefinitionZh;
        }

        if (details.Groups.Count == 0 && details.DirectGloss.Length > 0)
        {
            details.Groups.Add(new PartOfSpeechGroup
            {
                PartOfSpeech = string.Empty,
                Senses = new List<Sense> { new() { DefinitionZh = details.DirectGloss } }
            });
        }

        return details;
    }

    private static void AddSense(WordDetails details, string partOfSpeech, string definition)
    {
        if (definition.Length == 0)
        {
            return;
        }

        var group = details.Groups.FirstOrDefault(item =>
            string.Equals(item.PartOfSpeech, partOfSpeech, StringComparison.Ordinal));
        if (group is null)
        {
            group = new PartOfSpeechGroup { PartOfSpeech = partOfSpeech };
            details.Groups.Add(group);
        }

        group.Senses.Add(new Sense { DefinitionZh = definition });
    }

    private static string NormalizePartOfSpeech(string raw)
    {
        return raw.ToLowerInvariant() switch
        {
            "a" or "adj" => "adj.",
            "ad" or "adv" => "adv.",
            "vt" or "vi" or "v" => "v.",
            "int" or "interj" => "int.",
            "pl" => "复数",
            var other => other + "."
        };
    }

    private static string Normalize(string? word)
    {
        if (string.IsNullOrWhiteSpace(word))
        {
            return string.Empty;
        }

        var value = word.Trim().ToLowerInvariant();
        foreach (var ch in value)
        {
            // 词典只收 ASCII 单词，含空格或其他字符的短语直接交给在线引擎。
            if (ch > 127)
            {
                return string.Empty;
            }
        }

        return value;
    }
}
