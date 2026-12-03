using System;
using System.Collections.Generic;

namespace GuluPet.Chat
{
    public class ChatMessage
    {
        public string Role { get; set; }        // user / assistant
        public string Text { get; set; }
        public DateTime AtLocal { get; set; } = DateTime.Now;

        public bool IsUser { get { return string.Equals(Role, "user", StringComparison.OrdinalIgnoreCase); } }

        public string TimeText { get { return AtLocal.ToString("HH:mm"); } }
    }

    public class ChatReply
    {
        public string Full { get; set; } = "";
        /// <summary>给宠物气泡用的精简版（默认限制 36 字）。</summary>
        public string Short { get; set; } = "";
        public string Backend { get; set; } = "skill";
        public bool IsError { get; set; }
    }

    public class ChatHistoryFile
    {
        public List<ChatMessage> Messages { get; set; } = new List<ChatMessage>();
    }
}
