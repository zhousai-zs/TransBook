# 第三方数据与许可

## ECDICT

TransBook 内置的离线英汉词典由 ECDICT 编译而成（`src/TransBook/Resources/ecdict.bin`，
由 `tools/build-dict.py` 生成）。

- 项目地址：https://github.com/skywind3000/ECDICT
- 许可：MIT License

```
MIT License

Copyright (c) 2025 Linwei

Permission is hereby granted, free of charge, to any person obtaining a copy
of this software and associated documentation files (the "Software"), to deal
in the Software without restriction, including without limitation the rights
to use, copy, modify, merge, publish, distribute, sublicense, and/or sell
copies of the Software, and to permit persons to whom the Software is
furnished to do so, subject to the following conditions:

The above copyright notice and this permission notice shall be included in all
copies or substantial portions of the Software.

THE SOFTWARE IS PROVIDED "AS IS", WITHOUT WARRANTY OF ANY KIND, EXPRESS OR
IMPLIED, INCLUDING BUT NOT LIMITED TO THE WARRANTIES OF MERCHANTABILITY,
FITNESS FOR A PARTICULAR PURPOSE AND NONINFRINGEMENT. IN NO EVENT SHALL THE
AUTHORS OR COPYRIGHT HOLDERS BE LIABLE FOR ANY CLAIM, DAMAGES OR OTHER
LIABILITY, WHETHER IN AN ACTION OF CONTRACT, TORT OR OTHERWISE, ARISING FROM,
OUT OF OR IN CONNECTION WITH THE SOFTWARE OR THE USE OR OTHER DEALINGS IN THE
SOFTWARE.
```

## 数据筛选说明

完整 ECDICT 包含约 340 万词条（含短语、专有名词和人名地名）。为保证程序体积，
`tools/build-dict.py` 只保留同时满足以下条件的词条：

- 纯英文单词（小写、可含连字符和撇号），不含短语和空格；
- 有中文释义；
- 带考试标签（中考 / 高考 / CET-4 / CET-6 / 考研 / TOEFL / IELTS / GRE）或
  BNC / COCA 词频排名进入前 60000。

最终约 5.8 万条，约 3.8MB。离线词典只覆盖单词，短语和句子仍需联网。
