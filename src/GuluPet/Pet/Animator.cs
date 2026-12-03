using System;
using GuluPet.Core;

namespace GuluPet.Pet
{
    /// <summary>单个状态的播放器：按清单帧率推进帧，一次性状态播完由外部切回待机。</summary>
    public class Animator
    {
        private Skin _skin;
        private AnimState _state;
        private int _frame;
        private double _acc;
        private bool _finished;

        public string StateName { get { return _state == null ? "" : _state.Name; } }
        public bool Finished { get { return _finished; } }
        public int FrameIndex { get { return _frame; } }
        public double TargetFps { get { return _state == null ? 8 : _state.Fps; } }
        public bool Loop { get { return _state == null || _state.Loop; } }

        public void SetSkin(Skin skin)
        {
            _skin = skin;
            _state = null;
        }

        public Skin Skin { get { return _skin; } }

        /// <summary>播放某状态。同状态重复调用不会重置（除非 force）。</summary>
        public void Play(string stateName, bool force = false)
        {
            if (_skin == null) return;
            if (!force && _state != null && _state.Name == stateName) return;
            var st = _skin.GetState(stateName);
            if (st == null) return;
            if (st.Frames == null || st.Frames.Length == 0) return;
            _state = st;
            _frame = 0;
            _acc = 0;
            _finished = false;
        }

        /// <summary>推进时间，返回当前帧文件名。</summary>
        public string Advance(double dtMs)
        {
            if (_state == null) return null;
            _acc += dtMs;
            var frameMs = _state.FrameMs;
            while (_acc >= frameMs)
            {
                _acc -= frameMs;
                if (_frame + 1 < _state.Frames.Length)
                {
                    _frame++;
                }
                else if (_state.Loop)
                {
                    _frame = 0;
                }
                else
                {
                    _finished = true;
                    break;
                }
            }
            if (_frame >= _state.Frames.Length) _frame = 0;
            return _state.Frames[_frame];
        }

        public string CurrentFrameFile()
        {
            if (_state == null || _state.Frames == null || _state.Frames.Length == 0) return null;
            if (_frame >= _state.Frames.Length) _frame = 0;
            return _state.Frames[_frame];
        }
    }
}
