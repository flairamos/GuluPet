using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Globalization;

namespace GuluPet.Capture
{
    /// <summary>一次 Append 的匹配结果。</summary>
    public struct ScrollMatch
    {
        /// <summary>是否与上一帧成功对齐。</summary>
        public bool Matched;

        /// <summary>本次追加的行数（Matched=false 时为 0）。</summary>
        public int NewRows;

        /// <summary>是否判定“已经滚到底 / 无法继续”。</summary>
        public bool ReachedEnd;

        public override string ToString()
        {
            return "matched=" + Matched + " newRows=" + NewRows + " end=" + ReachedEnd;
        }
    }

    /// <summary>
    /// 滚动截长图的纯算法部分：吃“按时间顺序抓到的同尺寸 BGRA 帧”，吐出拼接好的长图。
    ///
    /// 每帧的处理流程：
    ///   1. 横向降采样到 200px 并转灰度（纵向保持 1:1，保证 dy 是像素级精确的）；
    ///   2. 在上一帧里搜索当前帧内容的垂直位移 dy：NCC 粗搜（dy 逐步长 1、带内隔行隔列采样）
    ///      → 细搜（全分辨率，最优附近 ±2）；
    ///   3. 匹配成功且 dy≥3 → 把当前帧“底部 dy 行”追加进分块长图缓冲；
    ///   4. 没动（dy≈0）或抖动 → ReachedEnd；往回滚 → 反向匹配后 Matched=false；
    ///      完全对不上（切页/弹窗/动画）→ 不追加、也不换锚点，等下一帧再试。
    ///
    /// 匹配带为什么取“重叠区纵向中间 1/2、横向中间 1/3”：
    ///   页面顶部常驻固定栏（导航条、标题栏）、底部常驻悬浮按钮/状态条，它们在每一帧里都停在
    ///   同一位置，不随滚动移动；如果把整块重叠区都拿去算相关，这部分固定像素会持续给真值偏移
    ///   “拖后腿”，把匹配度压到阈值以下。所以纵向只取重叠区的中间 1/2，上下各留 1/4 躲开固定元素。
    ///   之所以从“中间 1/3”放宽到“中间 1/2”：1/3 时带太窄，容易整块落在纯色块/大面积渐变上，
    ///   此时 NCC 只剩噪声，真值反而输给某个“两段渐变恰好同形”的错误偏移；加宽后采样点翻倍，
    ///   判别力明显更稳（1080 高的帧典型有 ~180 行 × 68 列 ≈ 12000 个采样点参与 NCC）。
    ///   横向同理只取中间 1/3：右侧滚动条/悬浮球、左侧固定侧边栏都不参与计算。
    ///
    /// 线程：非线程安全，调用方需保证同一实例串行调用。
    /// </summary>
    public sealed class ScrollStitcher : IDisposable
    {
        // ================= 可调常量（附调参依据） =================

        /// <summary>
        /// 降采样目标宽度。200px 能保留文字行的横向结构（字间距、块分隔），
        /// 同时把单帧相关计算量压到 1920 宽的 1/10 以下；再窄会让整行文字糊成一坨，误匹配率上升。
        /// </summary>
        private const int TargetSmallWidth = 200;

        /// <summary>长图分块行数：512 行 × 1920 宽 × 4B ≈ 3.9MB 一块，扩容次数少、也不至于产生大对象碎片。</summary>
        private const int ChunkRows = 512;

        /// <summary>
        /// NCC 匹配阈值。自检里同内容 + ±2 噪声的真值偏移 NCC ≈ 0.995，错误偏移普遍 &lt; 0.6；
        /// 取 0.90 是给抓屏抖动、缩放/压缩差异留余量，同时不至于把错误偏移也放进来。
        /// </summary>
        private const double NccMatchThreshold = 0.90;

        /// <summary>
        /// dy 小于该值视为“没有有效滚动”（上下抖动 / 滚到底）。鼠标滚轮一格通常 40~120 行，
        /// 触摸板也能到 10 行以上，3 行以下不可能是用户真想滚动。
        /// </summary>
        private const int MinNewRows = 3;

        /// <summary>
        /// 粗搜步长（像素）。取 1 而不是 2：内容经过缩放/抗锯齿后，峰值可能只有 1~2 行宽
        /// （实测把真值偏移挪 1 行，NCC 就从 0.997 掉到 0.84），步长 2 会直接跨过峰值、锁定到旁边
        /// 的错误位置。粗搜的额外开销靠“隔行隔列采样”抵消（见 CoarseRowStride / CoarseColStride）。
        /// </summary>
        private const int CoarseStep = 1;

        /// <summary>细搜半径：粗搜结果左右各 2 行内用全分辨率逐像素比较，给出最终判决分数。</summary>
        private const int FineRadius = 2;

        /// <summary>粗搜时匹配带的高度上限。带再高对“排序候选”也没多少帮助，封顶后开销可控。</summary>
        private const int CoarseBandRows = 128;

        /// <summary>
        /// 粗搜采样步长：行、列各隔一个取一个。注意这与“dy 步长”是两回事——真值偏移处两个采样
        /// 网格严格对齐，所以采样不会漏掉正确偏移；它只是把打分噪声从 ~1% 抬到 ~2%，足够排序用。
        /// </summary>
        private const int CoarseRowStride = 2;
        private const int CoarseColStride = 2;

        /// <summary>匹配带的最小行数，低于该行数统计意义太弱，直接跳过该 dy。</summary>
        private const int MinBandRows = 12;

        /// <summary>
        /// 匹配时必须保留的最小重叠行数。dy ≤ height - 24 的含义是：一次滚动超过帧高 95% 时
        /// （几乎整屏换掉、重叠不足 24 行）匹配的置信度太低，宁可返回 Matched=false 交给宿主处理，
        /// 也不能把错误内容拼进长图。
        /// </summary>
        private const int MinimumOverlapRows = 24;

        /// <summary>
        /// 匹配带的最小灰度方差（每采样点）。低于它的带基本是纯色/极缓渐变，NCC 只剩噪声：
        /// 既可能埋掉真值，也可能让“两段方向相同的渐变”在任意偏移上凑出 0.9+ 的假峰。
        /// 4 对应标准差 2 个灰阶，比抓屏噪声略高一点。
        /// </summary>
        private const double MinBandVariance = 4.0;

        /// <summary>
        /// “完全没动”的判定余量：前向最优 NCC 必须比 dy=0 的 NCC 高出这个差值，才认为真的滚了。
        /// 否则像纯色/大面积渐变这种“平移几行也几乎一样”的页面，会被误判成一直在滚动。
        /// </summary>
        private const double StillMargin = 0.02;

        // ================= 状态 =================

        private readonly int _width;
        private readonly int _height;
        private readonly int _maxOutputHeight;
        private readonly int _stride;       // width * 4，BGRA 紧凑排列
        private readonly int _chunkRows;    // 单块实际行数（maxOutputHeight 很小时不必按 512 分配）
        private readonly int _chunkBytes;

        private readonly List<byte[]> _chunks = new List<byte[]>();
        private int _rowsInLastChunk;
        private int _totalRows;
        private bool _capReached;
        private bool _hasPrev;
        private bool _disposed;

        // 降采样灰度帧（width 缩到 _smallW，高度保持 _height）
        private readonly int _smallW;
        private readonly int[] _colMap;
        private readonly int _corrLeft;
        private readonly int _corrRight;
        private readonly byte[] _prevSmall;
        private readonly byte[] _curSmall;

        /// <summary>当前已拼好的长图高度（含新增待提交部分）。</summary>
        public int CurrentHeight { get { return _totalRows; } }

        /// <summary>创建拼接器。width/height 是抓取区域的像素尺寸（每帧 BGRA，stride = width*4）。</summary>
        /// <param name="maxOutputHeight">长图高度上限，超过即截断并让 ReachedEnd=true。</param>
        public ScrollStitcher(int width, int height, int maxOutputHeight = 20000)
        {
            if (width <= 0) throw new ArgumentOutOfRangeException("width", "抓取宽度必须大于 0");
            if (height <= 0) throw new ArgumentOutOfRangeException("height", "抓取高度必须大于 0");
            if (maxOutputHeight <= 0) throw new ArgumentOutOfRangeException("maxOutputHeight", "长图高度上限必须大于 0");

            _width = width;
            _height = height;
            _maxOutputHeight = maxOutputHeight;
            _stride = width * 4;
            _chunkRows = Math.Min(ChunkRows, maxOutputHeight);
            _chunkBytes = _chunkRows * _stride;

            _smallW = Math.Min(width, TargetSmallWidth);
            _colMap = new int[_smallW];
            for (int x = 0; x < _smallW; x++)
            {
                // 最近邻列采样：一次乘法算完整帧列映射，之后每帧只读 _smallW 列
                _colMap[x] = (int)((long)x * width / _smallW);
            }

            // 横向中间 1/3，避开滚动条、固定侧栏；太窄时退化为整宽，避免采样点太少
            _corrLeft = _smallW / 3;
            _corrRight = _smallW - _smallW / 3;
            if (_corrRight - _corrLeft < 8)
            {
                _corrLeft = 0;
                _corrRight = _smallW;
            }

            _prevSmall = new byte[_smallW * _height];
            _curSmall = new byte[_smallW * _height];
        }

        // =====================================================================
        // 公开契约
        // =====================================================================

        /// <summary>
        /// 交给一帧（BGRA，width*height*4，stride=width*4，顶行在前）。
        /// 返回匹配结果：是否与上一帧成功对齐、以及本次新增了多少行。
        /// </summary>
        public ScrollMatch Append(byte[] frame)
        {
            ThrowIfDisposed();
            if (frame == null) throw new ArgumentNullException("frame");

            int need = _height * _stride;
            if (frame.Length < need)
            {
                throw new ArgumentException(
                    "帧数据不足：需要 " + need + " 字节（" + _width + "×" + _height + " BGRA，stride=" + _stride +
                    "），实际收到 " + frame.Length + " 字节", "frame");
            }

            // 已经到上限：不再消耗 CPU 做匹配，直接把“到头”这个结论重复告诉宿主
            if (_totalRows >= _maxOutputHeight)
            {
                _capReached = true;
                return new ScrollMatch { Matched = false, NewRows = 0, ReachedEnd = true };
            }

            BuildSmall(frame, _curSmall);

            // ---- 首帧：直接作为长图的开头 ----
            if (!_hasPrev)
            {
                int written = AppendRows(frame, 0, _height);
                Buffer.BlockCopy(_curSmall, 0, _prevSmall, 0, _curSmall.Length);
                _hasPrev = true;
                return new ScrollMatch { Matched = true, NewRows = written, ReachedEnd = written < _height || _capReached };
            }

            // ---- 1) 前向匹配：当前帧内容相对上一帧向上移动了 dy 行 ----
            double nccForward;
            int dy = FindOffset(_prevSmall, _curSmall, out nccForward);
            double nccStill = StillNcc();

            bool forwardOk = nccForward >= NccMatchThreshold
                             && dy >= MinNewRows
                             && (nccStill < NccMatchThreshold || nccForward > nccStill + StillMargin);

            // 整块匹配失败时，用下半部分再试一次（避开固定工具栏/桌面）
            if (!forwardOk)
            {
                double nccLower;
                int dyLower = FindOffsetLowerBand(_prevSmall, _curSmall, out nccLower);
                if (nccLower >= NccMatchThreshold && dyLower >= MinNewRows)
                {
                    Core.Log.Info("长图：整块匹配失败，下半带命中 dy=" + dyLower + " ncc=" + nccLower.ToString("0.000"));
                    dy = dyLower;
                    nccForward = nccLower;
                    forwardOk = true;
                }
            }

            if (forwardOk)
            {
                int written = AppendRows(frame, _height - dy, dy);
                Buffer.BlockCopy(_curSmall, 0, _prevSmall, 0, _curSmall.Length);
                return new ScrollMatch { Matched = true, NewRows = written, ReachedEnd = written < dy || _capReached };
            }

            // ---- 2) 没有有效位移：滚到底 / 原地抖动 ----
            // 两种证据都算到底：dy=0 的相关度已经很高（画面一模一样），或者找到了 1~2 行的微小位移（抖动）。
            if (nccStill >= NccMatchThreshold || (nccForward >= NccMatchThreshold && dy < MinNewRows))
            {
                Buffer.BlockCopy(_curSmall, 0, _prevSmall, 0, _curSmall.Length);
                return new ScrollMatch { Matched = false, NewRows = 0, ReachedEnd = true };
            }

            // ---- 3) 反向匹配：上一帧内容相对当前帧向上移动 → 用户往回滚了 ----
            // 把两组降采样图对调再跑一次同一个匹配函数，就是在判断“当前帧内容是上一帧内容的上半部分”。
            double nccBack;
            int back = FindOffset(_curSmall, _prevSmall, out nccBack);
            if (nccBack >= NccMatchThreshold && back >= MinNewRows)
            {
                // 长图不动，但锚点要跟着用户的新位置走，否则回滚之后的正向滚动会一直对不上
                Buffer.BlockCopy(_curSmall, 0, _prevSmall, 0, _curSmall.Length);
                return new ScrollMatch { Matched = false, NewRows = 0, ReachedEnd = false };
            }

            // ---- 4) 完全对不上：切页、弹窗、动画、抓屏失败…… 不追加、不换锚点，等下一帧 ----
            return new ScrollMatch { Matched = false, NewRows = 0, ReachedEnd = _capReached };
        }

        /// <summary>结束采集，返回整张长图（BGRA，宽=width，高=CurrentHeight）。可重复调用，不清空数据。</summary>
        public byte[] Finish(out int outWidth, out int outHeight)
        {
            ThrowIfDisposed();
            outWidth = _width;
            outHeight = _totalRows;

            long total = (long)_width * _totalRows * 4L;
            if (total <= 0) return new byte[0];
            if (total > int.MaxValue)
            {
                throw new OutOfMemoryException("长图过大：" + _width + "×" + _totalRows + " BGRA 超过 2GB，无法一次性返回");
            }

            var result = new byte[(int)total];
            int row = 0;
            for (int i = 0; i < _chunks.Count; i++)
            {
                int rows = Math.Min(_chunkRows, _totalRows - row);
                if (rows <= 0) break;
                Buffer.BlockCopy(_chunks[i], 0, result, row * _stride, rows * _stride);
                row += rows;
            }
            return result;
        }

        /// <summary>放弃当前会话（清空长图与上一帧状态），实例可继续使用。</summary>
        public void Reset()
        {
            _chunks.Clear();
            _rowsInLastChunk = 0;
            _totalRows = 0;
            _capReached = false;
            _hasPrev = false;
        }

        public void Dispose()
        {
            if (_disposed) return;
            _disposed = true;
            _chunks.Clear();
            _rowsInLastChunk = 0;
            _totalRows = 0;
            _hasPrev = false;
        }

        private void ThrowIfDisposed()
        {
            if (_disposed) throw new ObjectDisposedException("ScrollStitcher", "拼接器已释放，请重新创建");
        }

        // =====================================================================
        // 降采样
        // =====================================================================

        /// <summary>
        /// 把一帧 BGRA 转成“宽度 200、高度不变”的灰度图。
        /// 纵向不做压缩是刻意的：dy 必须以像素为单位精确（滚轮一格就是几十行），
        /// 一旦纵向也按比例缩小，dy 精度就掉到缩放倍数上了；横向压缩只为省算力，不影响纵向精度。
        /// </summary>
        private void BuildSmall(byte[] frame, byte[] dst)
        {
            int[] map = _colMap;
            int sw = _smallW;
            int stride = _stride;

            for (int y = 0; y < _height; y++)
            {
                int srcRow = y * stride;
                int dstRow = y * sw;
                for (int x = 0; x < sw; x++)
                {
                    int p = srcRow + map[x] * 4;
                    int b = frame[p];
                    int g = frame[p + 1];
                    int r = frame[p + 2];
                    // BT.601 亮度，权重和恰为 256（定点数，无浮点开销）
                    dst[dstRow + x] = (byte)((r * 77 + g * 150 + b * 29) >> 8);
                }
            }
        }

        // =====================================================================
        // 匹配
        // =====================================================================

        /// <summary>
        /// 在 anchor 中寻找 target 的垂直位移 dy：target[y] ≈ anchor[y + dy]。
        /// anchor 是上一帧、target 是当前帧时，dy&gt;0 就表示“内容整体向上滚了 dy 行”。
        /// </summary>
        /// <summary>
        /// 只用"下半部分"再匹配一次：选区里带了固定工具栏 / 桌面 / 标题栏时，
        /// 上半截不动会把整块 NCC 拉低，这里避开上半截能救回绝大多数真实场景。
        /// </summary>
        private int FindOffsetLowerBand(byte[] anchor, byte[] target, out double bestNcc)
        {
            bestNcc = -1;
            int h = _height;
            int bandTop = (int)(h * 0.45);
            int bandH = h - bandTop;
            if (bandH > (int)(h * 0.45)) bandH = (int)(h * 0.45);
            if (bandH < MinBandRows) return 0;

            int maxDy = h - bandTop - bandH;
            if (maxDy < MinNewRows) return 0;

            int bestDy = 0;
            double best = -1;
            for (int dy = MinNewRows; dy <= maxDy; dy += 2)
            {
                double ncc = Ncc(anchor, dy + bandTop, target, bandTop, bandH, CoarseRowStride, CoarseColStride);
                if (ncc > best) { best = ncc; bestDy = dy; }
            }

            // 在粗搜结果附近用逐行步长再确认一次
            int lo = Math.Max(MinNewRows, bestDy - 3);
            int hi = Math.Min(maxDy, bestDy + 3);
            for (int dy = lo; dy <= hi; dy++)
            {
                double ncc = Ncc(anchor, dy + bandTop, target, bandTop, bandH, 1, CoarseColStride);
                if (ncc > best) { best = ncc; bestDy = dy; }
            }

            bestNcc = best;
            return bestDy;
        }

        private int FindOffset(byte[] anchor, byte[] target, out double bestNcc)
        {
            bestNcc = -1;
            int h = _height;
            int maxDy = h - MinimumOverlapRows;
            if (maxDy < 1) return 0;

            int coarseDy1 = -1, coarseDy2 = -1;
            double coarseNcc1 = double.NegativeInfinity, coarseNcc2 = double.NegativeInfinity;

            // ---- 粗搜：dy 逐步长 1、带内隔行隔列采样，先锁定大致位置 ----
            for (int dy = 1; dy <= maxDy; dy += CoarseStep)
            {
                int overlap = h - dy;
                int bandH = overlap / 2;
                if (bandH > CoarseBandRows) bandH = CoarseBandRows;
                if (bandH < MinBandRows) continue;

                int bandTop = overlap / 4;          // 重叠区的中间 1/2
                double ncc = Ncc(anchor, dy + bandTop, target, bandTop, bandH, CoarseRowStride, CoarseColStride);

                if (ncc > coarseNcc1)
                {
                    coarseNcc2 = coarseNcc1;
                    coarseDy2 = coarseDy1;
                    coarseNcc1 = ncc;
                    coarseDy1 = dy;
                }
                else if (ncc > coarseNcc2)
                {
                    coarseNcc2 = ncc;
                    coarseDy2 = dy;
                }
            }
            if (coarseDy1 < 0) return 0;

            // ---- 细搜：在粗搜前两名附近用全分辨率逐像素比较，得到最终判决分数 ----
            int bestDy = coarseDy1;
            FineSearch(anchor, target, coarseDy1, maxDy, ref bestDy, ref bestNcc);

            // 主候选没到阈值时再试次优位置（粗搜被采样噪声带偏时的兜底），避免漏掉真值
            if (bestNcc < NccMatchThreshold && coarseDy2 >= 0 && Math.Abs(coarseDy2 - coarseDy1) > FineRadius * 2)
            {
                FineSearch(anchor, target, coarseDy2, maxDy, ref bestDy, ref bestNcc);
            }
            return bestDy;
        }

        /// <summary>在粗搜候选 center 的 ±FineRadius 范围内用完整匹配带、全分辨率计算 NCC。</summary>
        private void FineSearch(byte[] anchor, byte[] target, int center, int maxDy, ref int bestDy, ref double bestNcc)
        {
            int h = _height;
            int lo = Math.Max(1, center - FineRadius);
            int hi = Math.Min(maxDy, center + FineRadius);

            for (int dy = lo; dy <= hi; dy++)
            {
                int overlap = h - dy;
                int bandH = overlap / 2;
                if (bandH < MinBandRows) continue;

                int bandTop = overlap / 4;
                double ncc = Ncc(anchor, dy + bandTop, target, bandTop, bandH, 1, 1);
                if (ncc > bestNcc)
                {
                    bestNcc = ncc;
                    bestDy = dy;
                }
            }
        }

        /// <summary>dy = 0 的相关度：两帧在同一位置比对，用来判断“画面根本没变”。</summary>
        private double StillNcc()
        {
            int bandH = _height / 2;
            if (bandH < MinBandRows) return 0;
            int bandTop = _height / 4;
            return Ncc(_prevSmall, bandTop, _curSmall, bandTop, bandH, 1, 1);
        }

        /// <summary>
        /// 归一化互相关（NCC）：anchor[anchorTop .. anchorTop+rows) 与 target[targetTop .. targetTop+rows)
        /// 在横向中间 1/3 上的相关系数，返回 [-1, 1]。对整体亮度/对比度变化免疫，
        /// 所以抓屏的 Gamma 差异、深浅色主题切换都不会把匹配度拉低。
        /// 全程整数累加（long），只在最后做一次 sqrt，避免每像素浮点开销。
        /// rowStride / colStride 用于粗搜时降采样（&gt;1 时只取隔行/隔列的点），细搜传 1。
        /// </summary>
        private double Ncc(byte[] anchor, int anchorTop, byte[] target, int targetTop, int rows, int rowStride, int colStride)
        {
            int sw = _smallW;
            int x0 = _corrLeft;
            int x1 = _corrRight;

            long sumA = 0, sumT = 0, sumAA = 0, sumTT = 0, sumAT = 0;
            int n = 0;
            for (int y = 0; y < rows; y += rowStride)
            {
                int ai = (anchorTop + y) * sw;
                int ti = (targetTop + y) * sw;
                for (int x = x0; x < x1; x += colStride)
                {
                    int av = anchor[ai + x];
                    int tv = target[ti + x];
                    sumA += av;
                    sumT += tv;
                    sumAA += av * av;   // ≤ 65025，int 内安全
                    sumTT += tv * tv;
                    sumAT += av * tv;
                    n++;
                }
            }
            return NormalizedCorrelation(sumA, sumT, sumAA, sumTT, sumAT, n);
        }

        private static double NormalizedCorrelation(long sumA, long sumT, long sumAA, long sumTT, long sumAT, int n)
        {
            if (n < 8) return 0;

            long varA = n * sumAA - sumA * sumA;   // n·Σa² - (Σa)²，等于 n²·方差
            long varT = n * sumTT - sumT * sumT;
            if (varA <= 0 || varT <= 0) return 0;  // 某一边是纯色（方差为 0），无法定义相关度

            // 方差太小说明这块像素几乎没有内容（纯色/极缓渐变），此时相关系数是噪声说了算
            // ——真值可能被埋掉，错误偏移也可能凑出假峰，一律视为“这次比较没有信息量”。
            double minVar = MinBandVariance * (double)n * n;
            if (varA < minVar || varT < minVar) return 0;

            double denom = Math.Sqrt((double)varA * (double)varT);
            if (denom <= 0) return 0;

            double num = (double)((long)n * sumAT) - (double)sumA * (double)sumT;
            double r = num / denom;
            if (r > 1) return 1;
            if (r < -1) return -1;
            return r;
        }

        // =====================================================================
        // 分块长图缓冲
        // =====================================================================

        /// <summary>
        /// 把 frame 从 srcRow 开始的 rowCount 行追加到长图，返回真正写入的行数
        /// （达到 maxOutputHeight 时会少写，并把 _capReached 置位）。按 512 行一块追加，避免大数组反复扩容。
        /// </summary>
        private int AppendRows(byte[] frame, int srcRow, int rowCount)
        {
            int room = _maxOutputHeight - _totalRows;
            if (room <= 0)
            {
                _capReached = true;
                return 0;
            }
            if (rowCount > room)
            {
                rowCount = room;
                _capReached = true;
            }

            int written = 0;
            while (written < rowCount)
            {
                if (_chunks.Count == 0 || _rowsInLastChunk >= _chunkRows)
                {
                    _chunks.Add(new byte[_chunkBytes]);
                    _rowsInLastChunk = 0;
                }

                byte[] chunk = _chunks[_chunks.Count - 1];
                int n = rowCount - written;
                int canRows = _chunkRows - _rowsInLastChunk;
                if (n > canRows) n = canRows;

                Buffer.BlockCopy(frame, (srcRow + written) * _stride, chunk, _rowsInLastChunk * _stride, n * _stride);
                _rowsInLastChunk += n;
                _totalRows += n;
                written += n;
            }

            if (_totalRows >= _maxOutputHeight) _capReached = true;
            return written;
        }

        // =====================================================================
        // 自检
        // =====================================================================

        /// <summary>自检：用程序生成的“长图内容”模拟滚动，验证拼接结果与原始内容一致。</summary>
        public static bool SelfCheck(out string detail)
        {
            var sw = Stopwatch.StartNew();
            try
            {
                const int W = 800;          // 帧宽
                const int H = 400;          // 帧高
                const int PageH = 2000;     // 虚拟长图高度
                const int Frames = 6;       // 帧数（首帧 + 5 次滚动）
                const int Step = 300;       // 每次滚动 300 行，理论成品高 400 + 5×300 = 1900

                byte[] page = BuildSyntheticPage(W, PageH);
                byte[] stitched;
                int stitchedW, stitchedH;
                int matched = 0;

                using (var stitcher = new ScrollStitcher(W, H))
                {
                    for (int i = 0; i < Frames; i++)
                    {
                        int y0 = i * Step;
                        ScrollMatch m = stitcher.Append(CropFrame(page, W, PageH, y0, H, 1000 + i));
                        if (m.Matched) matched++;
                        else
                        {
                            detail = "fail: 第 " + (i + 1) + " 帧未匹配（y0=" + y0 + "，当前高 " + stitcher.CurrentHeight + "）";
                            return false;
                        }
                    }
                    stitched = stitcher.Finish(out stitchedW, out stitchedH);
                }

                if (stitchedW != W)
                {
                    detail = "fail: 输出宽度 " + stitchedW + " != " + W;
                    return false;
                }
                if (stitchedH < 1800)
                {
                    detail = "fail: 输出高度 " + stitchedH + " < 1800";
                    return false;
                }

                // 与原始长图逐通道比较平均绝对误差（只看 BGR，A 恒为 255）
                int rows = Math.Min(stitchedH, PageH);
                long sum = 0, count = 0;
                for (int y = 0; y < rows; y++)
                {
                    int off = y * W * 4;
                    for (int x = 0; x < W; x++)
                    {
                        int p = off + x * 4;
                        sum += Math.Abs(stitched[p] - page[p]);
                        sum += Math.Abs(stitched[p + 1] - page[p + 1]);
                        sum += Math.Abs(stitched[p + 2] - page[p + 2]);
                        count += 3;
                    }
                }
                double mae = count == 0 ? 999.0 : (double)sum / count;
                if (mae >= 3.0)
                {
                    detail = string.Format(CultureInfo.InvariantCulture,
                        "fail: h={0} mae={1:0.00} (期望 < 3.00) matches={2}", stitchedH, mae, matched);
                    return false;
                }

                string backMsg, endMsg;
                bool backOk = CheckScrollBack(out backMsg);
                bool endOk = CheckEndAndCap(out endMsg);

                detail = string.Format(CultureInfo.InvariantCulture,
                    "ok h={0} w={1} mae={2:0.00} matches={3} back={4} end={5} {6}ms",
                    stitchedH, stitchedW, mae, matched,
                    backOk ? "ok" : "FAIL(" + backMsg + ")",
                    endOk ? "ok" : "FAIL(" + endMsg + ")",
                    sw.ElapsedMilliseconds);
                return backOk && endOk;
            }
            catch (Exception ex)
            {
                detail = "fail: " + ex.GetType().Name + " " + ex.Message;
                return false;
            }
        }

        /// <summary>往回滚：应当 Matched=false / ReachedEnd=false，且长图不被改动。</summary>
        private static bool CheckScrollBack(out string msg)
        {
            const int W = 400, H = 240, PageH = 1200;
            byte[] page = BuildSyntheticPage(W, PageH);
            using (var stitcher = new ScrollStitcher(W, H))
            {
                ScrollMatch m1 = stitcher.Append(CropFrame(page, W, PageH, 0, H, 21));
                ScrollMatch m2 = stitcher.Append(CropFrame(page, W, PageH, 200, H, 22));
                int heightBefore = stitcher.CurrentHeight;
                ScrollMatch m3 = stitcher.Append(CropFrame(page, W, PageH, 40, H, 23)); // 回滚 160 行

                if (!m1.Matched || !m2.Matched || m1.NewRows != H || m2.NewRows != 200)
                {
                    msg = "下滚两帧应匹配（dy=200）";
                    return false;
                }
                if (m3.Matched || m3.ReachedEnd)
                {
                    msg = "回滚未被识别（matched=" + m3.Matched + " end=" + m3.ReachedEnd + "）";
                    return false;
                }
                if (stitcher.CurrentHeight != heightBefore)
                {
                    msg = "回滚改动了长图";
                    return false;
                }
                msg = "ok";
                return true;
            }
        }

        /// <summary>滚到底（重复帧）与超过高度上限时的截断行为。</summary>
        private static bool CheckEndAndCap(out string msg)
        {
            const int W = 400, H = 240, PageH = 800;
            byte[] page = BuildSyntheticPage(W, PageH);

            using (var stitcher = new ScrollStitcher(W, H))
            {
                byte[] first = CropFrame(page, W, PageH, 0, H, 31);
                stitcher.Append(first);
                ScrollMatch again = stitcher.Append((byte[])first.Clone());
                if (!again.ReachedEnd || again.Matched || again.NewRows != 0)
                {
                    msg = "重复帧应判到底且不追加（end=" + again.ReachedEnd + " newRows=" + again.NewRows + "）";
                    return false;
                }
                if (stitcher.CurrentHeight != H)
                {
                    msg = "重复帧改动了长图";
                    return false;
                }
            }

            using (var capped = new ScrollStitcher(W, H, 300))
            {
                capped.Append(CropFrame(page, W, PageH, 0, H, 32));                 // 240 行
                ScrollMatch m2 = capped.Append(CropFrame(page, W, PageH, 200, H, 33)); // 新增 200 行，只剩 60 行空间
                int w, h;
                byte[] img = capped.Finish(out w, out h);
                if (!m2.Matched || m2.NewRows != 60 || !m2.ReachedEnd)
                {
                    msg = "超上限截断不正确（newRows=" + m2.NewRows + " end=" + m2.ReachedEnd + "）";
                    return false;
                }
                if (h != 300 || img.Length != W * 300 * 4)
                {
                    msg = "超上限后成品高 " + h + "（期望 300）";
                    return false;
                }
            }

            msg = "ok";
            return true;
        }

        // ---- 自检用的合成素材 ----

        /// <summary>
        /// 生成一张确定性的“虚拟网页”：浅色渐变底 + 一行行随机字块 + 偶发分隔线。
        /// 刻意模拟真实抓屏的形态——纵向到处是硬边（字块、下划线），且内容沿 Y 不重复。
        /// 不这么做的话：纯平滑渐变会让任意偏移都“看起来很像”，整块纯色又会让 NCC 只剩噪声，
        /// 两种极端都测不出匹配是否真对齐。所有颜色都用绝对色（不是叠加增量），避免像素被刷成
        /// 纯黑/纯白后出现大片零方差区域。
        /// </summary>
        private static byte[] BuildSyntheticPage(int w, int h)
        {
            var px = new byte[w * h * 4];
            uint s = 0x9E3779B9u;

            // 1) 浅色渐变底（像网页背景）
            for (int y = 0; y < h; y++)
            {
                int t = y * 255 / Math.Max(1, h - 1);
                FillRow(px, y, w, 240 - t / 8, 243 - t / 8, 247 - t / 10);
            }

            // 2) 一行行“文字”：字块贴在各自行的基线上，高度/宽度/深浅都随机
            int y0 = 12;
            while (y0 < h - 16)
            {
                s = NextRand(s); int lineH = 9 + (int)(s % 7);      // 行高 9..15
                s = NextRand(s); int gap = 9 + (int)(s % 12);       // 行距 9..20
                s = NextRand(s); int x = 6 + (int)(s % 24u);        // 左缩进

                while (x < w - 10)
                {
                    s = NextRand(s); int gw = 3 + (int)(s % 14);    // 字宽 3..16
                    s = NextRand(s); int gh = 4 + (int)(s % 9);     // 字高 4..12
                    if (gh > lineH) gh = lineH;
                    s = NextRand(s); int shade = 24 + (int)(s % 96);
                    s = NextRand(s); int pad = 2 + (int)(s % 7);    // 字距
                    FillRect(px, w, h, x, y0 + (lineH - gh), gw, gh, shade + 14, shade + 4, shade);
                    x += gw + pad;
                }

                y0 += lineH;
                s = NextRand(s);
                if ((s & 3) == 0)
                {
                    int shade = 140 + (int)(s % 80);
                    FillRect(px, w, h, 0, y0, w, 1 + (int)((s >> 8) & 1), shade + 14, shade + 8, shade);
                    y0 += 2;
                }
                y0 += gap;
            }
            return px;
        }

        private static void FillRow(byte[] px, int y, int w, int b, int g, int r)
        {
            int off = y * w * 4;
            for (int x = 0; x < w; x++)
            {
                int p = off + x * 4;
                px[p] = (byte)Clamp255(b);
                px[p + 1] = (byte)Clamp255(g);
                px[p + 2] = (byte)Clamp255(r);
                px[p + 3] = 255;
            }
        }

        private static void FillRect(byte[] px, int w, int h, int x0, int y0, int rw, int rh, int b, int g, int r)
        {
            if (x0 < 0) x0 = 0;
            if (y0 < 0) y0 = 0;
            int x1 = Math.Min(w, x0 + rw);
            int y1 = Math.Min(h, y0 + rh);
            byte bb = (byte)Clamp255(b), gg = (byte)Clamp255(g), rr = (byte)Clamp255(r);
            for (int y = y0; y < y1; y++)
            {
                int off = y * w * 4;
                for (int x = x0; x < x1; x++)
                {
                    int p = off + x * 4;
                    px[p] = bb;
                    px[p + 1] = gg;
                    px[p + 2] = rr;
                }
            }
        }

        /// <summary>从虚拟长图裁一帧 [y0, y0+frameH)，并叠加 ±2 的逐通道噪声（模拟抓屏/压缩误差）。</summary>
        private static byte[] CropFrame(byte[] page, int pageW, int pageH, int y0, int frameH, int seed)
        {
            if (y0 < 0) y0 = 0;
            if (y0 + frameH > pageH)
            {
                throw new ArgumentOutOfRangeException("y0",
                    "自检素材越界：y0=" + y0 + " frameH=" + frameH + " 超出虚拟长图高度 " + pageH +
                    "（这里必须抛错，静默裁短会让 Append 收到长度不足的帧）");
            }

            var frame = new byte[frameH * pageW * 4];
            Buffer.BlockCopy(page, y0 * pageW * 4, frame, 0, frame.Length);

            uint s = (uint)seed * 2654435761u + 1u;
            for (int i = 0; i < frame.Length; i += 4)
            {
                s = NextRand(s); int n0 = (int)(s % 5u) - 2;
                s = NextRand(s); int n1 = (int)(s % 5u) - 2;
                s = NextRand(s); int n2 = (int)(s % 5u) - 2;
                frame[i] = (byte)Clamp255(frame[i] + n0);
                frame[i + 1] = (byte)Clamp255(frame[i + 1] + n1);
                frame[i + 2] = (byte)Clamp255(frame[i + 2] + n2);
                // alpha 保持不变
            }
            return frame;
        }

        /// <summary>xorshift32：比 System.Random 快且跨运行完全确定，自检结果可复现。</summary>
        private static uint NextRand(uint s)
        {
            s ^= s << 13;
            s ^= s >> 17;
            s ^= s << 5;
            return s;
        }

        private static int Clamp255(int v)
        {
            if (v < 0) return 0;
            if (v > 255) return 255;
            return v;
        }
    }
}
