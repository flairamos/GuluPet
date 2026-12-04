using System;
using System.Collections.Generic;
using System.Windows.Threading;
using GuluPet.Core;
using GuluPet.Interop;

namespace GuluPet.Pet
{
    public class FoodItem
    {
        public string Id { get; set; }
        public string Name { get; set; }
        public string Desc { get; set; }
        public double Satiety { get; set; }
        public double Mood { get; set; }
        public double Affection { get; set; }
    }

    /// <summary>
    /// 行为调度器（宠物大脑）：待机行为、漫步、睡觉、互动养成、情绪。
    /// 所有主动行为在执行前都要经过不打扰检查（工作模式 / 全屏 / 正在演出）。
    /// </summary>
    public class PetBrain
    {
        public static readonly FoodItem[] Foods =
        {
            new FoodItem { Id = "fish",  Name = "小鱼干",   Desc = "咸香酥脆，日常口粮",   Satiety = 22, Mood = 8,  Affection = 4 },
            new FoodItem { Id = "pudding", Name = "奶油布丁", Desc = "甜甜的，心情会变好",   Satiety = 30, Mood = 14, Affection = 6 },
            new FoodItem { Id = "jelly", Name = "星空果冻", Desc = "闪闪发光的小点心",       Satiety = 16, Mood = 18, Affection = 5 }
        };

        private PetWindow _pet;
        private DispatcherTimer _heartbeat;
        private readonly Random _rnd = new Random();

        private DateTime _lastInteractionLocal = DateTime.Now;
        private DateTime _nextWalkLocal = DateTime.Now.AddSeconds(25);
        private DateTime _nextChatLocal = DateTime.Now.AddMinutes(3);
        private DateTime _nextHungerLocal = DateTime.Now.AddMinutes(20);
        private DateTime _nextEmotionCheck = DateTime.Now.AddSeconds(10);
        private DateTime _nextSadShow = DateTime.Now.AddMinutes(2);
        private DateTime _nextHappyShow = DateTime.Now.AddMinutes(1);
        private DateTime _lastLevelCheck = DateTime.Now;
        private int _lastLevel = 1;
        private bool _sleeping;
        private int _touchBurst;
        private DateTime _touchBurstStart = DateTime.Now;
        private bool _stopped;

        public bool IsSleeping { get { return _sleeping; } }

        public void Attach(PetWindow pet)
        {
            _pet = pet;
            _lastLevel = App.PetState.Current.Level;
            pet.PartTouched += OnPartTouched;
        }

        public void Start()
        {
            _heartbeat = new DispatcherTimer(DispatcherPriority.Background);
            _heartbeat.Interval = TimeSpan.FromSeconds(4);
            _heartbeat.Tick += (s, e) => Heartbeat();
            _heartbeat.Start();
            _stopped = false;
            ScheduleNext();
        }

        public void Stop()
        {
            _stopped = true;
            if (_heartbeat != null && _heartbeat.IsEnabled) _heartbeat.Stop();
        }

        private void ScheduleNext()
        {
            var now = DateTime.Now;
            _nextWalkLocal = now.AddSeconds(_rnd.Next(35, 100));
            _nextChatLocal = now.AddSeconds(_rnd.Next(120, 300));
        }

        // =====================================================================
        // 心跳：驱动闲置行为
        // =====================================================================
        private void Heartbeat()
        {
            if (_stopped || _pet == null) return;
            var cfg = App.Settings.Current;
            var now = DateTime.Now;

            App.PetState.Tick();

            double idleSeconds = WindowFx.IdleSeconds();

            // 1) 入睡 / 唤醒
            if (!_sleeping && idleSeconds > 240 && _pet.IsVisible && !_pet.IsBusy)
            {
                EnterSleep();
            }
            else if (_sleeping && idleSeconds < 6)
            {
                WakeUp(true);
            }

            if (_sleeping) return;

            // 2) 工作模式：不做任何主动演出
            if (cfg.WorkMode)
            {
                if (_pet.CurrentState != "idle" && !_pet.IsBusy) _pet.PlayState("idle", true);
                return;
            }

            // 3) 首次问候由 App 在启动流程里统一处理（这样"错过闹钟"的提示不会被问候顶掉）

            // 4) 情绪刷新 + 情绪驱动的表现（F4-5）
            if (now > _nextEmotionCheck)
            {
                _nextEmotionCheck = now.AddSeconds(20);
                ApplyEmotion();
            }
            var emo = App.PetState.Current.Emotion;
            if (!_pet.IsBusy && idleSeconds < 150)
            {
                if (emo == Emotion.Sad && now > _nextSadShow)
                {
                    _nextSadShow = now.AddSeconds(_rnd.Next(150, 360));
                    _nextHappyShow = now.AddSeconds(60);
                    _pet.PlayState("sad", true);
                    if (cfg.ShowBubbles) _pet.Say(App.Quotes.Get("hunger", cfg.PetName), 3800);
                }
                else if (emo == Emotion.Happy && now > _nextHappyShow)
                {
                    _nextHappyShow = now.AddSeconds(_rnd.Next(120, 300));
                    _nextSadShow = now.AddSeconds(60);
                    if (_rnd.NextDouble() < 0.6) _pet.PlayState("happy", true);
                }
            }

            // 5) 等级提升
            var lv = App.PetState.Current.Level;
            if (lv > _lastLevel)
            {
                _lastLevel = lv;
                _pet.PlayState("jump", true);
                _pet.Say(App.Quotes.Get("level_up", cfg.PetName), 4200);
            }
            else _lastLevel = lv;

            // 6) 漫步（用户离开时不乱跑）
            if (!_pet.IsBusy && idleSeconds < 120 && now > _nextWalkLocal)
            {
                _nextWalkLocal = now.AddSeconds(_rnd.Next(45, 140));
                if (_rnd.NextDouble() < 0.75) _pet.WalkRandom(_rnd.Next(140, 420));
            }

            // 7) 后台整理 + 回来汇报（G1）
            App.MaybeAutoOrganize(idleSeconds);
            if (idleSeconds < 20) App.FlushAutoOrganizeReport(_pet);

            // 7.5) 形象包声明的行为（D4：声明式，不执行脚本）
            CheckSkinBehaviors(now, idleSeconds);

            // 8) 自言自语（低频，避免打扰）
            if (!_pet.IsBusy && cfg.ShowBubbles && idleSeconds < 90 && now > _nextChatLocal && !App.IsDoNotDisturb)
            {
                _nextChatLocal = now.AddSeconds(_rnd.Next(180, 480));
                if (_rnd.NextDouble() < 0.55)
                    _pet.Say(App.Quotes.Idle(cfg.PetName), 3600);
            }

            // 8) 饿了（低频节流 + 勿扰/忙碌判断，避免长时间刷屏）
            if (!_pet.IsBusy && cfg.ShowBubbles && App.PetState.Current.Satiety < 18 &&
                !App.IsDoNotDisturb && now > _nextHungerLocal && _rnd.NextDouble() < 0.25)
            {
                _nextHungerLocal = now.AddMinutes(_rnd.Next(25, 45));
                _pet.Say(App.Quotes.Get("hunger", cfg.PetName), 3800);
            }
        }

        public void ApplyEmotion()
        {
            if (_pet == null) return;
            _pet.SetEmotion(App.PetState.Current.Emotion);
        }

        // =====================================================================
        // 睡觉 / 唤醒
        // =====================================================================
        public void EnterSleep()
        {
            if (_pet == null || _sleeping) return;
            if (App.Settings.Current.WorkMode) return;
            _sleeping = true;
            _pet.StopWalking();
            _pet.PlayState("sleep", true);
            if (App.Settings.Current.ShowBubbles && _rnd.NextDouble() < 0.5)
                _pet.Say(App.Quotes.Get("sleepy", App.Settings.Current.PetName), 3000);
        }

        public void WakeUp(bool animate)
        {
            if (!_sleeping) return;
            _sleeping = false;
            if (_pet == null) return;
            if (animate)
            {
                _pet.PlayState("wake", true);
                if (App.Settings.Current.ShowBubbles && _rnd.NextDouble() < 0.6)
                    _pet.Say(App.Quotes.Get("wake", App.Settings.Current.PetName), 3200);
            }
            else
            {
                _pet.PlayState("idle", true);
            }
        }

        // =====================================================================
        // 触摸互动
        // =====================================================================
        private readonly Dictionary<BehaviorRule, DateTime> _behaviorLast = new Dictionary<BehaviorRule, DateTime>();

        /// <summary>按形象包里声明的 behaviors 触发动作；同一规则有最小间隔，且受工作模式/勿扰抑制。</summary>
        private void CheckSkinBehaviors(DateTime now, double idleSeconds)
        {
            try
            {
                if (_pet == null || _pet.IsBusy) return;
                var cfg = App.Settings.Current;
                if (cfg.WorkMode || App.IsDoNotDisturb) return;
                var skin = _pet.CurrentSkin;
                if (skin == null || skin.Behaviors == null || skin.Behaviors.Count == 0) return;

                foreach (var rule in skin.Behaviors)
                {
                    if (!BehaviorRule.Matches(rule.When, idleSeconds, now)) continue;
                    DateTime last;
                    if (_behaviorLast.TryGetValue(rule, out last) &&
                        (now - last).TotalMinutes < Math.Max(5, rule.EveryMinutes)) continue;

                    _behaviorLast[rule] = now;
                    _pet.PlayState(string.IsNullOrWhiteSpace(rule.State) ? "happy" : rule.State, true);
                    if (cfg.ShowBubbles && !string.IsNullOrWhiteSpace(rule.Line))
                        _pet.Say(rule.Line, 3800);
                    Log.Info("形象行为触发: " + rule.When + " -> " + rule.State);
                    break;   // 一次只演一个
                }
            }
            catch (Exception ex) { Log.Warn("形象行为执行失败: " + ex.Message); }
        }

        private void OnPartTouched(string part)
        {
            if (_pet == null) return;
            var cfg = App.Settings.Current;
            _lastInteractionLocal = DateTime.Now;

            if (_sleeping) { WakeUp(true); return; }

            double amount = part == "head" ? 1.6 : (part == "tail" ? 1.0 : 1.3);
            App.PetState.PatHead(amount);

            // 连续互动：短时间内多次抚摸触发特殊演出
            if ((DateTime.Now - _touchBurstStart).TotalSeconds > 20) { _touchBurst = 0; _touchBurstStart = DateTime.Now; }
            _touchBurst++;

            if (_touchBurst >= 6 && _rnd.NextDouble() < 0.7)
            {
                _touchBurst = 0;
                _pet.PlayState("jump", true);
                _pet.Say("嘿嘿，好开心！", 3000);
            }
            else
            {
                if (_pet.CurrentState != "alarm") _pet.PlayState("happy", true);
                if (cfg.ShowBubbles) _pet.Say(App.Quotes.Part(part, cfg.PetName), 3200);
            }
            Bus.RaisePetStateChanged();
        }

        public void PatHead()
        {
            if (_pet == null) return;
            if (_sleeping) { WakeUp(true); return; }
            App.PetState.PatHead(1.6);
            _pet.PlayState("happy", true);
            if (App.Settings.Current.ShowBubbles)
                _pet.Say(App.Quotes.Part("head", App.Settings.Current.PetName), 3200);
        }

        // =====================================================================
        // 喂食
        // =====================================================================
        public void Feed(string foodId)
        {
            if (_pet == null) return;
            var food = Array.Find(Foods, f => f.Id == foodId) ?? Foods[0];
            var st = App.PetState.Current;
            _lastInteractionLocal = DateTime.Now;
            if (_sleeping) WakeUp(false);

            if (st.Satiety >= 96)
            {
                _pet.PlayState("sad", true);
                _pet.Say(App.Quotes.Get("feed_full", App.Settings.Current.PetName), 3400);
                return;
            }

            App.PetState.Feed(food.Satiety, food.Mood, food.Affection);
            _pet.PlayState("eat", true);
            if (App.Settings.Current.ShowBubbles)
                _pet.Say(food.Name + "！" + App.Quotes.Get("feed", App.Settings.Current.PetName), 3600);
        }

        // =====================================================================
        // 闹钟演出
        // =====================================================================
        public void PlayAlarmShow()
        {
            if (_pet == null) return;
            _sleeping = false;
            // 唤醒过渡 -> 叫醒演出
            _pet.PlayState("wake", true);
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(560) };
            timer.Tick += (s, e) =>
            {
                timer.Stop();
                if (_pet != null) _pet.PlayState("alarm", true);
            };
            timer.Start();
        }

        public void EndAlarmShow()
        {
            if (_pet == null) return;
            _pet.PlayState("idle", true);
            ApplyEmotion();
        }

        public void ReactSedentary()
        {
            if (_pet == null) return;
            if (_sleeping) WakeUp(true);
            _pet.PlayState("jump", true);
            if (App.Settings.Current.ShowBubbles)
                _pet.Say(App.Quotes.Get("sedentary", App.Settings.Current.PetName), 4200);
        }

        public void NotifyStash(string text)
        {
            if (_pet == null) return;
            Bus.RaiseStashChanged();
            if (!_pet.IsBusy) _pet.PlayState("happy", true);
            if (App.Settings.Current.ShowBubbles) _pet.Say(text, 3200);
        }

        public void ResetIdle()
        {
            _lastInteractionLocal = DateTime.Now;
            ScheduleNext();
        }
    }
}
