using System;
using System.Collections.Generic;

namespace GuluPet.Core
{
    /// <summary>语录库 + 规则引擎：按场景挑台词，尽量不重复。</summary>
    public class QuoteService
    {
        private readonly QuoteBank _bank = new QuoteBank();
        private readonly QuoteBank _bankEn = new QuoteBank();
        private bool _loadedEn;
        private readonly Random _rnd = new Random();
        private readonly Dictionary<string, string> _last = new Dictionary<string, string>();
        private bool _loaded;

        public void Load()
        {
            if (_loaded) return;
            _loaded = true;
            try
            {
                var json = Pet.SkinLibrary.ReadResourceText("assets/quotes.json");
                if (string.IsNullOrEmpty(json)) return;
                var bank = Json.LoadFromText<QuoteBank>(json);
                if (bank != null && bank.Lines != null)
                {
                    foreach (var kv in bank.Lines) _bank.Lines[kv.Key] = kv.Value;
                }
            }
            catch (Exception ex)
            {
                Log.Error("语录库加载失败", ex);
            }
        }

        /// <summary>英文语料（assets/quotes.en.json）；缺失的分类回退中文。</summary>
        private void LoadEnglish()
        {
            if (_loadedEn) return;
            _loadedEn = true;
            try
            {
                var json = Pet.SkinLibrary.ReadResourceText("assets/quotes.en.json");
                if (string.IsNullOrEmpty(json)) return;
                var bank = Json.LoadFromText<QuoteBank>(json);
                if (bank != null && bank.Lines != null)
                    foreach (var kv in bank.Lines) _bankEn.Lines[kv.Key] = kv.Value;
            }
            catch (Exception ex) { Log.Warn("英文语料加载失败: " + ex.Message); }
        }

        public string Get(string category, string petName = null)
        {
            Load();
            if (string.IsNullOrEmpty(category)) category = "idle";

            bool english = App.Settings != null && string.Equals(App.Settings.Current.Lang, "en", StringComparison.OrdinalIgnoreCase);
            if (english) LoadEnglish();

            List<string> list = null;
            bool ok = false;
            if (english)
            {
                ok = _bankEn.Lines.TryGetValue(category, out list) && list != null && list.Count > 0;
                if (!ok) ok = _bankEn.Lines.TryGetValue("idle", out list) && list != null && list.Count > 0;
            }
            if (!ok)
            {
                list = null;
                if (!_bank.Lines.TryGetValue(category, out list) || list == null || list.Count == 0)
                {
                    if (!_bank.Lines.TryGetValue("idle", out list) || list == null || list.Count == 0) return "……";
                }
            }

            string pick = list[_rnd.Next(list.Count)];
            if (list.Count > 1)
            {
                string last;
                if (_last.TryGetValue(category, out last) && last == pick)
                    pick = list[(_rnd.Next(list.Count) + 1) % list.Count];
            }
            _last[category] = pick;

            if (!string.IsNullOrEmpty(petName)) pick = pick.Replace("{n}", I18n.PetName(petName));
            else pick = pick.Replace("{n}", I18n.PetName(null));
            return pick;
        }

        public string Greeting(string petName)
        {
            int h = DateTime.Now.Hour;
            string key;
            if (h >= 5 && h < 11) key = "greet_morning";
            else if (h >= 11 && h < 14) key = "greet_noon";
            else if (h >= 14 && h < 18) key = "greet_afternoon";
            else if (h >= 18 && h < 23) key = "greet_evening";
            else key = "greet_night";
            return Get(key, petName);
        }

        public string Idle(string petName) { return Get("idle", petName); }

        public string Part(string part, string petName)
        {
            if (part == "head") return Get("pet_head", petName);
            if (part == "tail") return Get("pet_tail", petName);
            return Get("pet_body", petName);
        }
    }
}
