using System;
using System.Collections.Generic;
using System.IO;
using System.Text;

namespace GuluPet.Capture
{
    /// <summary>
    /// 纯 BCL 的 GIF89a 编码器（零 NuGet、无 System.Drawing、无 P/Invoke），用于屏幕录制导出。
    ///
    /// 实现要点：
    ///  * 屏幕像素没有透明语义：alpha 通道一律忽略，按不透明处理；GCE 透明标志恒为 0，
    ///    调色板也不预留透明色。
    ///  * 全局调色板：对最多 8 个抽样帧统计 5 位/通道（32×32×32）直方图，用中位切分
    ///    （median cut）生成至多 256 色，再对多帧共用。
    ///  * 索引映射：预先把 32³ 个颜色桶映射到调色板（最近邻），像素阶段只做一次查表，
    ///    避免逐像素 256 次距离计算。等价于一张有界缓存，内存固定且比字典更快。
    ///  * LZW：标准 GIF 变长 LZW，码表最大 4096，满表后写 Clear Code 并重置。
    ///  * 帧处置：所有帧都是覆盖整个逻辑屏幕的不透明帧，处置方式用 1（Do Not Dispose）。
    ///    这样每帧都会完整覆盖上一帧，不需要“恢复背景”；若用 2（Restore to Background），
    ///    部分查看器会在两帧之间闪一下背景色。
    /// </summary>
    public static class GifEncoder
    {
        private const int MaxPaletteEntries = 256;
        private const int HistogramBuckets = 32 * 32 * 32;
        private const int LzwHashSize = 8192;          // 2×码表大小，开放寻址
        private const int LzwHashMask = LzwHashSize - 1;
        private const int LzwMaxCodes = 4096;

        private static readonly byte[] Gif89aHeader = { 0x47, 0x49, 0x46, 0x38, 0x39, 0x61 }; // "GIF89a"
        private static readonly byte[] NetscapeLoopExtension =
        {
            0x21, 0xFF, 0x0B,                                                          // 扩展引导 + Application Extension + 块长 11
            0x4E, 0x45, 0x54, 0x53, 0x43, 0x41, 0x50, 0x45, 0x32, 0x2E, 0x30,        // "NETSCAPE2.0"
            0x03, 0x01, 0x00, 0x00, 0x00                                              // 子块：01 00 00（循环 0 次 = 无限）
        };

        /// <summary>把若干帧 BGRA 像素编码为循环动画 GIF89a 文件。</summary>
        /// <param name="path">输出路径</param>
        /// <param name="frames">每帧都是 width*height*4 字节的 BGRA（Stride = width*4，顶部行在前）</param>
        /// <param name="width">帧宽</param>
        /// <param name="height">帧高</param>
        /// <param name="delayMs">每帧延时（会被就近对齐到 GIF 的 1/100 秒）</param>
        /// <param name="loop">是否循环播放</param>
        /// <param name="progress">可选进度回调 (已完成帧数, 总帧数)</param>
        public static void Encode(string path, IReadOnlyList<byte[]> frames, int width, int height,
                                  int delayMs, bool loop = true, Action<int, int> progress = null)
        {
            if (string.IsNullOrEmpty(path))
                throw new ArgumentException("输出路径不能为空。", nameof(path));
            if (frames == null)
                throw new ArgumentException("帧列表不能为 null。", nameof(frames));
            if (frames.Count == 0)
                throw new ArgumentException("至少需要一帧。", nameof(frames));
            if (width <= 0)
                throw new ArgumentException("宽度必须大于 0。", nameof(width));
            if (height <= 0)
                throw new ArgumentException("高度必须大于 0。", nameof(height));
            if (width > 65535)
                throw new ArgumentException("GIF 宽度不能超过 65535。", nameof(width));
            if (height > 65535)
                throw new ArgumentException("GIF 高度不能超过 65535。", nameof(height));
            if (delayMs < 0)
                throw new ArgumentException("帧延时必须为非负数。", nameof(delayMs));

            long pixelsLong = (long)width * height;
            long frameBytesLong = pixelsLong * 4L;
            if (frameBytesLong > int.MaxValue)
                throw new ArgumentException("单帧像素数据超过 2GB，无法编码。", nameof(width));
            int pixelCount = (int)pixelsLong;
            int frameBytes = (int)frameBytesLong;

            // 先完整校验所有帧，避免非法输入产生半个文件。
            for (int i = 0; i < frames.Count; i++)
            {
                byte[] frame = frames[i];
                if (frame == null || frame.Length != frameBytes)
                {
                    string actual = frame == null ? "null" : frame.Length.ToString();
                    throw new ArgumentException(
                        "第 " + i + " 帧的字节长度应为 " + frameBytes + "，实际为 " + actual + "。",
                        nameof(frames));
                }
            }

            // GIF 延时单位是 1/100 秒，四舍五入到最近的厘秒。
            int delayCs = (int)Math.Min(65535L, ((long)delayMs + 5L) / 10L);

            byte[] paletteR, paletteG, paletteB;
            int paletteCount;
            byte[] colorToIndex;
            BuildPalette(frames, width, height,
                         out paletteR, out paletteG, out paletteB,
                         out paletteCount, out colorToIndex);

            int tableSize = 2;
            while (tableSize < paletteCount)
                tableSize <<= 1;
            int colorBits = 1;
            while ((1 << colorBits) < tableSize)
                colorBits++;
            if (colorBits > 8)
                colorBits = 8; // paletteCount <= 256，这里仅作防御
            int minCodeSize = colorBits < 2 ? 2 : colorBits; // GIF 规定最小码长至少为 2

            // 逻辑屏幕描述符共 7 字节：宽、高、打包字段、背景色索引、像素纵横比。
            byte[] logicalScreen = new byte[7];
            logicalScreen[0] = (byte)(width & 0xFF);
            logicalScreen[1] = (byte)((width >> 8) & 0xFF);
            logicalScreen[2] = (byte)(height & 0xFF);
            logicalScreen[3] = (byte)((height >> 8) & 0xFF);
            logicalScreen[4] = (byte)(0x80 | ((colorBits - 1) << 4) | (colorBits - 1)); // GCT 存在 + 色深 + 表大小
            logicalScreen[5] = 0; // 背景色索引；帧全屏覆盖，实际不会显示
            logicalScreen[6] = 0; // 像素纵横比

            byte[] globalColorTable = new byte[tableSize * 3];
            for (int i = 0; i < tableSize; i++)
            {
                int src = i < paletteCount ? i : paletteCount - 1;
                globalColorTable[i * 3] = paletteR[src];
                globalColorTable[i * 3 + 1] = paletteG[src];
                globalColorTable[i * 3 + 2] = paletteB[src];
            }

            byte[] indices = new byte[pixelCount];
            using (var stream = new FileStream(path, FileMode.Create, FileAccess.Write, FileShare.None,
                                               64 * 1024, FileOptions.SequentialScan))
            {
                stream.Write(Gif89aHeader, 0, Gif89aHeader.Length);
                stream.Write(logicalScreen, 0, logicalScreen.Length);
                stream.Write(globalColorTable, 0, globalColorTable.Length);
                if (loop)
                    stream.Write(NetscapeLoopExtension, 0, NetscapeLoopExtension.Length);

                var lzw = new BlockWriter(stream);
                for (int f = 0; f < frames.Count; f++)
                {
                    MapFrame(frames[f], colorToIndex, indices);
                    WriteGraphicControlExtension(stream, delayCs);
                    WriteImageDescriptor(stream, width, height);
                    stream.WriteByte((byte)minCodeSize);
                    LzwEncode(indices, minCodeSize, lzw);

                    if (progress != null)
                    {
                        try { progress(f + 1, frames.Count); }
                        catch { /* 进度回调的异常不能影响编码 */ }
                    }
                }

                stream.WriteByte(0x3B); // Trailer
            }
        }

        /// <summary>自检：编码 3 帧纯色/渐变图，校验文件头、尾、帧数、尺寸。</summary>
        public static bool SelfCheck(out string detail)
        {
            string dir = null;
            string file = null;
            try
            {
                dir = Path.Combine(Path.GetTempPath(), "GuluPetGifSelfCheck_" + Guid.NewGuid().ToString("N"));
                Directory.CreateDirectory(dir);
                file = Path.Combine(dir, "selftest.gif");

                const int width = 32;
                const int height = 24;
                var frames = new List<byte[]>(3);
                for (int f = 0; f < 3; f++)
                {
                    byte[] pixels = new byte[width * height * 4];
                    for (int y = 0; y < height; y++)
                    {
                        for (int x = 0; x < width; x++)
                        {
                            int o = (y * width + x) * 4;
                            int gx = x * 255 / (width - 1);
                            int gy = y * 255 / (height - 1);
                            byte b = 0;
                            byte g = 0;
                            byte r = 0;
                            if (f == 0) { r = (byte)gx; g = (byte)gy; b = 48; }
                            else if (f == 1) { g = (byte)gx; b = (byte)gy; r = 48; }
                            else { b = (byte)gx; r = (byte)gy; g = 48; }
                            pixels[o] = b;       // B
                            pixels[o + 1] = g;   // G
                            pixels[o + 2] = r;   // R
                            pixels[o + 3] = 255; // A：编码时忽略，按不透明处理
                        }
                    }
                    frames.Add(pixels);
                }

                Encode(file, frames, width, height, 100, true, null);
                byte[] bytes = File.ReadAllBytes(file);
                string error = ValidateGif(bytes, width, height, 3);
                if (error != null)
                {
                    detail = "fail: " + error;
                    return false;
                }

                detail = "ok 3 frames " + bytes.Length + " bytes";
                return true;
            }
            catch (Exception ex)
            {
                detail = "fail: " + ex.GetType().Name + ": " + ex.Message;
                return false;
            }
            finally
            {
                try { if (file != null && File.Exists(file)) File.Delete(file); } catch { }
                try { if (dir != null && Directory.Exists(dir)) Directory.Delete(dir, true); } catch { }
            }
        }

        // ------------------------------------------------------------------
        // 调色板：直方图 + 中位切分
        // ------------------------------------------------------------------

        private sealed class ColorBox
        {
            public int Start;
            public int End;
            public long PixelCount;
            public int MinR;
            public int MaxR;
            public int MinG;
            public int MaxG;
            public int MinB;
            public int MaxB;
            public int Range;
        }

        private static void BuildPalette(IReadOnlyList<byte[]> frames, int width, int height,
                                         out byte[] paletteR, out byte[] paletteG, out byte[] paletteB,
                                         out int paletteCount, out byte[] colorToIndex)
        {
            int pixelCount = width * height;

            int[] histogram = new int[HistogramBuckets];
            long[] sumR = new long[HistogramBuckets];
            long[] sumG = new long[HistogramBuckets];
            long[] sumB = new long[HistogramBuckets];

            // 抽样最多 8 帧（含首尾），每帧最多约 50 万像素；屏幕内容用全局调色板足够。
            int sampleFrameCount = Math.Min(8, frames.Count);
            int sampleStep = pixelCount > 500000 ? pixelCount / 500000 : 1;

            for (int s = 0; s < sampleFrameCount; s++)
            {
                int frameIndex = sampleFrameCount <= 1
                    ? 0
                    : (int)((long)s * (frames.Count - 1) / (sampleFrameCount - 1));
                byte[] source = frames[frameIndex];
                int start = sampleStep > 1 ? (s * 131) % sampleStep : 0;
                for (int p = start; p < pixelCount; p += sampleStep)
                {
                    int o = p << 2; // BGRA
                    int b = source[o];
                    int g = source[o + 1];
                    int r = source[o + 2]; // alpha 忽略：屏幕内容一律不透明
                    int key = ((r & 0xF8) << 7) | ((g & 0xF8) << 2) | (b >> 3);
                    histogram[key]++;
                    sumR[key] += r;
                    sumG[key] += g;
                    sumB[key] += b;
                }
            }

            int bucketCount = 0;
            int[] bucketIds = new int[HistogramBuckets];
            for (int i = 0; i < HistogramBuckets; i++)
            {
                if (histogram[i] != 0)
                    bucketIds[bucketCount++] = i;
            }

            // 极端情况：所有帧都是同一颜色；仍需至少 1 个调色板项。
            if (bucketCount == 0)
            {
                paletteR = new byte[] { 0 };
                paletteG = new byte[] { 0 };
                paletteB = new byte[] { 0 };
                paletteCount = 1;
                colorToIndex = new byte[HistogramBuckets];
                return;
            }

            int[] bucketPixels = new int[bucketCount];
            byte[] bucketR5 = new byte[bucketCount];
            byte[] bucketG5 = new byte[bucketCount];
            byte[] bucketB5 = new byte[bucketCount];
            int[] order = new int[bucketCount];
            for (int i = 0; i < bucketCount; i++)
            {
                int id = bucketIds[i];
                bucketPixels[i] = histogram[id];
                bucketR5[i] = (byte)((id >> 10) & 31);
                bucketG5[i] = (byte)((id >> 5) & 31);
                bucketB5[i] = (byte)(id & 31);
                order[i] = i;
            }

            var boxes = new List<ColorBox>(MaxPaletteEntries);
            boxes.Add(CreateBox(0, bucketCount, order, bucketPixels, bucketR5, bucketG5, bucketB5));

            int[] tempOrder = new int[bucketCount];
            int[] counting = new int[32];

            while (boxes.Count < MaxPaletteEntries)
            {
                int bestIndex = -1;
                long bestScore = -1;
                int bestRange = 0;
                for (int i = 0; i < boxes.Count; i++)
                {
                    ColorBox candidate = boxes[i];
                    if (candidate.Range == 0)
                        continue;
                    long score = (long)candidate.Range * candidate.PixelCount;
                    if (score > bestScore || (score == bestScore && candidate.Range > bestRange))
                    {
                        bestScore = score;
                        bestRange = candidate.Range;
                        bestIndex = i;
                    }
                }

                if (bestIndex < 0)
                    break;

                ColorBox box = boxes[bestIndex];
                int rRange = box.MaxR - box.MinR;
                int gRange = box.MaxG - box.MinG;
                int bRange = box.MaxB - box.MinB;
                int channel;
                if (rRange >= gRange && rRange >= bRange)
                    channel = 0;
                else if (gRange >= bRange)
                    channel = 1;
                else
                    channel = 2;

                CountingSort(order, box.Start, box.End, channel,
                             bucketR5, bucketG5, bucketB5, tempOrder, counting);

                long total = box.PixelCount;
                long accumulated = 0;
                int split = box.End - 1;
                for (int i = box.Start; i < box.End - 1; i++)
                {
                    accumulated += bucketPixels[order[i]];
                    if (accumulated * 2 >= total)
                    {
                        split = i + 1;
                        break;
                    }
                }
                if (split <= box.Start)
                    split = box.Start + 1;
                if (split >= box.End)
                    split = box.End - 1;

                boxes[bestIndex] = CreateBox(box.Start, split, order, bucketPixels,
                                             bucketR5, bucketG5, bucketB5);
                boxes.Add(CreateBox(split, box.End, order, bucketPixels,
                                    bucketR5, bucketG5, bucketB5));
            }

            // 每个盒子的加权平均色作为调色板代表色，并去掉重复项。
            int boxCount = boxes.Count;
            byte[] tempR = new byte[boxCount];
            byte[] tempG = new byte[boxCount];
            byte[] tempB = new byte[boxCount];
            var seen = new Dictionary<int, int>(boxCount);
            int actualCount = 0;
            for (int i = 0; i < boxCount; i++)
            {
                ColorBox box = boxes[i];
                long total = 0;
                long sr = 0;
                long sg = 0;
                long sb = 0;
                for (int j = box.Start; j < box.End; j++)
                {
                    int id = bucketIds[order[j]];
                    long c = histogram[id];
                    total += c;
                    sr += sumR[id];
                    sg += sumG[id];
                    sb += sumB[id];
                }
                if (total == 0)
                    continue;

                byte r = (byte)((sr + total / 2) / total);
                byte g = (byte)((sg + total / 2) / total);
                byte b = (byte)((sb + total / 2) / total);
                int rgb = (r << 16) | (g << 8) | b;
                if (seen.ContainsKey(rgb))
                    continue;
                seen[rgb] = actualCount;
                tempR[actualCount] = r;
                tempG[actualCount] = g;
                tempB[actualCount] = b;
                actualCount++;
            }

            if (actualCount == 0)
            {
                tempR[0] = 0;
                tempG[0] = 0;
                tempB[0] = 0;
                actualCount = 1;
            }

            paletteR = new byte[actualCount];
            paletteG = new byte[actualCount];
            paletteB = new byte[actualCount];
            Array.Copy(tempR, paletteR, actualCount);
            Array.Copy(tempG, paletteG, actualCount);
            Array.Copy(tempB, paletteB, actualCount);

            // 为 32³ 个颜色桶预计算最近调色板索引。非空桶用实际平均色，空桶用桶中心色。
            // 这一步把逐像素的 O(256) 最近邻搜索降为一次数组查表。
            colorToIndex = new byte[HistogramBuckets];
            for (int key = 0; key < HistogramBuckets; key++)
            {
                int r;
                int g;
                int b;
                int c = histogram[key];
                if (c > 0)
                {
                    r = (int)((sumR[key] + c / 2) / c);
                    g = (int)((sumG[key] + c / 2) / c);
                    b = (int)((sumB[key] + c / 2) / c);
                }
                else
                {
                    r = (((key >> 10) & 31) << 3) | 4;
                    g = (((key >> 5) & 31) << 3) | 4;
                    b = ((key & 31) << 3) | 4;
                }

                int best = 0;
                int bestDistance = int.MaxValue;
                for (int i = 0; i < actualCount; i++)
                {
                    int dr = r - paletteR[i];
                    int dg = g - paletteG[i];
                    int db = b - paletteB[i];
                    int distance = dr * dr + dg * dg + db * db;
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = i;
                        if (distance == 0)
                            break;
                    }
                }
                colorToIndex[key] = (byte)best;
            }

            paletteCount = actualCount;
        }

        private static ColorBox CreateBox(int start, int end, int[] order, int[] bucketPixels,
                                          byte[] bucketR5, byte[] bucketG5, byte[] bucketB5)
        {
            int minR = 31, maxR = 0;
            int minG = 31, maxG = 0;
            int minB = 31, maxB = 0;
            long pixels = 0;
            for (int i = start; i < end; i++)
            {
                int idx = order[i];
                int r = bucketR5[idx];
                int g = bucketG5[idx];
                int b = bucketB5[idx];
                if (r < minR) minR = r;
                if (r > maxR) maxR = r;
                if (g < minG) minG = g;
                if (g > maxG) maxG = g;
                if (b < minB) minB = b;
                if (b > maxB) maxB = b;
                pixels += bucketPixels[idx];
            }

            int range = Math.Max(maxR - minR, Math.Max(maxG - minG, maxB - minB));
            return new ColorBox
            {
                Start = start,
                End = end,
                PixelCount = pixels,
                MinR = minR,
                MaxR = maxR,
                MinG = minG,
                MaxG = maxG,
                MinB = minB,
                MaxB = maxB,
                Range = range
            };
        }

        private static void CountingSort(int[] order, int start, int end, int channel,
                                         byte[] bucketR5, byte[] bucketG5, byte[] bucketB5,
                                         int[] temp, int[] counting)
        {
            byte[] coords = channel == 0 ? bucketR5 : (channel == 1 ? bucketG5 : bucketB5);
            Array.Clear(counting, 0, 32);
            for (int i = start; i < end; i++)
                counting[coords[order[i]]]++;

            int offset = start;
            for (int value = 0; value < 32; value++)
            {
                int count = counting[value];
                counting[value] = offset;
                offset += count;
            }

            for (int i = start; i < end; i++)
            {
                int idx = order[i];
                temp[counting[coords[idx]]++] = idx;
            }
            Array.Copy(temp, start, order, start, end - start);
        }

        private static void MapFrame(byte[] source, byte[] colorToIndex, byte[] indices)
        {
            int count = indices.Length;
            int o = 0;
            for (int p = 0; p < count; p++, o += 4)
            {
                int key = ((source[o + 2] & 0xF8) << 7) |
                          ((source[o + 1] & 0xF8) << 2) |
                          (source[o] >> 3);
                indices[p] = colorToIndex[key];
            }
        }

        // ------------------------------------------------------------------
        // GIF 块写入
        // ------------------------------------------------------------------

        private static void WriteGraphicControlExtension(Stream stream, int delayCs)
        {
            stream.WriteByte(0x21);                          // Extension Introducer
            stream.WriteByte(0xF9);                          // Graphic Control Label
            stream.WriteByte(0x04);                          // Block Size
            stream.WriteByte(0x04);                          // Disposal = 1 (Do Not Dispose)，无透明标志
            stream.WriteByte((byte)(delayCs & 0xFF));        // Delay Time，单位 1/100 秒
            stream.WriteByte((byte)((delayCs >> 8) & 0xFF));
            stream.WriteByte(0x00);                          // Transparent Color Index
            stream.WriteByte(0x00);                          // Block Terminator
        }

        private static void WriteImageDescriptor(Stream stream, int width, int height)
        {
            stream.WriteByte(0x2C);                          // Image Separator
            stream.WriteByte(0x00);                          // Left
            stream.WriteByte(0x00);
            stream.WriteByte(0x00);                          // Top
            stream.WriteByte(0x00);
            stream.WriteByte((byte)(width & 0xFF));          // Width
            stream.WriteByte((byte)((width >> 8) & 0xFF));
            stream.WriteByte((byte)(height & 0xFF));         // Height
            stream.WriteByte((byte)((height >> 8) & 0xFF));
            stream.WriteByte(0x00);                          // 无局部色表、无交错
        }

        // ------------------------------------------------------------------
        // GIF 变长 LZW
        // ------------------------------------------------------------------

        private static void LzwEncode(byte[] indices, int minCodeSize, BlockWriter writer)
        {
            int clearCode = 1 << minCodeSize;
            int endCode = clearCode + 1;
            int nextCode = endCode + 1;
            int codeSize = minCodeSize + 1;

            int[] keys = writer.HashKeys;
            int[] values = writer.HashValues;
            Array.Fill(keys, -1);

            writer.WriteCode(clearCode, codeSize);

            int prefix = indices[0];
            for (int i = 1; i < indices.Length; i++)
            {
                int suffix = indices[i];
                int key = (prefix << 8) | suffix;
                int slot = HashKey(key);
                while (true)
                {
                    int stored = keys[slot];
                    if (stored == key)
                    {
                        prefix = values[slot];
                        break;
                    }
                    if (stored < 0)
                    {
                        writer.WriteCode(prefix, codeSize);

                        if (nextCode < LzwMaxCodes)
                        {
                            keys[slot] = key;
                            values[slot] = nextCode;
                            nextCode++;

                            // 解码器的码表比编码器晚一项。经过推导和实测，GIF 的位宽应在本编码器
                            // 的下一个可用码超过 2^codeSize 时增加（而不是超过 2^codeSize-1 时），
                            // 否则解码器会用旧位宽读取下一个码。
                            if (nextCode > (1 << codeSize) && codeSize < 12)
                                codeSize++;
                        }
                        else
                        {
                            writer.WriteCode(clearCode, codeSize);
                            Array.Fill(keys, -1);
                            nextCode = endCode + 1;
                            codeSize = minCodeSize + 1;
                        }

                        prefix = suffix;
                        break;
                    }
                    slot = (slot + 1) & LzwHashMask;
                }
            }

            writer.WriteCode(prefix, codeSize);
            writer.WriteCode(endCode, codeSize);
            writer.Finish(); // 冲刷剩余位 + 写 0x00 子块结束符
        }

        private static int HashKey(int key)
        {
            // Knuth 乘法散列；8192 槽位，码表最多 4096 项，负载 ≤ 50%。
            return (int)(unchecked((uint)key * 2654435761u) >> 19);
        }

        private sealed class BlockWriter
        {
            private readonly Stream _stream;
            private readonly byte[] _block = new byte[255];
            private int _pos;
            private uint _bits;
            private int _bitCount;

            public readonly int[] HashKeys = new int[LzwHashSize];
            public readonly int[] HashValues = new int[LzwHashSize];

            public BlockWriter(Stream stream)
            {
                _stream = stream;
            }

            public void WriteCode(int code, int size)
            {
                // GIF 的 LZW 位流是 LSB first。
                _bits |= (uint)code << _bitCount;
                _bitCount += size;
                while (_bitCount >= 8)
                {
                    _block[_pos++] = (byte)_bits;
                    _bits >>= 8;
                    _bitCount -= 8;
                    if (_pos == 255)
                        FlushBlock();
                }
            }

            public void Finish()
            {
                if (_bitCount > 0)
                {
                    _block[_pos++] = (byte)_bits;
                    _bits = 0;
                    _bitCount = 0;
                    if (_pos == 255)
                        FlushBlock();
                }
                if (_pos > 0)
                    FlushBlock();
                _stream.WriteByte(0x00); // 数据子块结束符
            }

            private void FlushBlock()
            {
                _stream.WriteByte((byte)_pos);
                _stream.Write(_block, 0, _pos);
                _pos = 0;
            }
        }

        // ------------------------------------------------------------------
        // SelfCheck 的轻量结构校验
        // ------------------------------------------------------------------

        private static string ValidateGif(byte[] data, int expectedWidth, int expectedHeight, int expectedFrames)
        {
            if (data.Length < 14)
                return "文件过短";
            if (data[0] != 0x47 || data[1] != 0x49 || data[2] != 0x46 ||
                data[3] != 0x38 || data[4] != 0x39 || data[5] != 0x61)
                return "文件头不是 GIF89a";
            if (data[data.Length - 1] != 0x3B)
                return "文件尾不是 0x3B";

            int width = data[6] | (data[7] << 8);
            int height = data[8] | (data[9] << 8);
            if (width != expectedWidth || height != expectedHeight)
                return "逻辑屏幕尺寸为 " + width + "x" + height + "，期望 " + expectedWidth + "x" + expectedHeight;

            int packed = data[10];
            bool hasGlobalTable = (packed & 0x80) != 0;
            int globalTableEntries = 2 << (packed & 0x07);
            int pos = 13;
            if (hasGlobalTable)
                pos += globalTableEntries * 3;
            if (pos > data.Length)
                return "全局调色板越界";

            int frameCount = 0;
            bool hasNetscape = false;
            bool hasTrailer = false;

            while (pos < data.Length)
            {
                byte marker = data[pos++];
                if (marker == 0x3B)
                {
                    if (pos != data.Length)
                        return "Trailer 之后还有多余字节";
                    hasTrailer = true;
                    break;
                }

                if (marker == 0x21)
                {
                    if (pos >= data.Length)
                        return "扩展块被截断";
                    byte label = data[pos++];
                    bool firstBlock = true;
                    while (true)
                    {
                        if (pos >= data.Length)
                            return "扩展子块被截断";
                        int size = data[pos++];
                        if (size == 0)
                            break;
                        if (pos + size > data.Length)
                            return "扩展子块越界";
                        if (firstBlock && label == 0xFF && size == 11 &&
                            Encoding.ASCII.GetString(data, pos, 11) == "NETSCAPE2.0")
                            hasNetscape = true;
                        pos += size;
                        firstBlock = false;
                    }
                }
                else if (marker == 0x2C)
                {
                    if (pos + 9 > data.Length)
                        return "图像描述符被截断";
                    int imageWidth = data[pos + 4] | (data[pos + 5] << 8);
                    int imageHeight = data[pos + 6] | (data[pos + 7] << 8);
                    int imagePacked = data[pos + 8];
                    pos += 9;

                    if (imageWidth != expectedWidth || imageHeight != expectedHeight)
                        return "第 " + (frameCount + 1) + " 帧尺寸为 " + imageWidth + "x" + imageHeight;

                    if ((imagePacked & 0x80) != 0)
                        pos += (2 << (imagePacked & 0x07)) * 3;
                    if (pos >= data.Length)
                        return "缺少 LZW 最小码长";
                    pos++; // LZW Minimum Code Size

                    while (true)
                    {
                        if (pos >= data.Length)
                            return "图像数据子块被截断";
                        int size = data[pos++];
                        if (size == 0)
                            break;
                        if (pos + size > data.Length)
                            return "图像数据子块越界";
                        pos += size;
                    }
                    frameCount++;
                }
                else
                {
                    return "未知块标记 0x" + marker.ToString("X2");
                }
            }

            if (!hasTrailer)
                return "缺少 Trailer";
            if (frameCount != expectedFrames)
                return "帧数为 " + frameCount + "，期望 " + expectedFrames;
            if (!hasNetscape)
                return "缺少 NETSCAPE2.0 循环扩展";
            return null;
        }
    }
}
