using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;

namespace Hermes.Storage
{
    internal sealed class DialogueOptions
    {
        internal string Address = "Sir";
        internal int Depth, CheckIn;

        internal void Validate()
        {
            if (Depth < 0 || Depth > 2 || CheckIn < 0 || CheckIn > 2 || Address == null ||
                Address.Length > 28 || (Address.Length != 0 && !Regex.IsMatch(Address,@"\A\p{L}+[’' -]?\p{L}*\z")))
                throw new InvalidDataException("Enter a short name or title, or leave it blank.");
        }

        internal bool AllowNotice(DateTime local)
        {
            return CheckIn == 0 || (CheckIn == 1 && local.Hour >= 18);
        }

        internal string AddressReply(string answer)
        {
            if (Address == "Sir" || answer == null) return answer;
            // Only change the salutation, never the quoted owner text.
            return new Regex(@", [sS]ir(?=[,.?!])").Replace(answer,Address.Length == 0 ? "" : ", " + Address,1);
        }
    }

    internal sealed partial class SettingsStore
    {
        private void EnsureDialogue()
        {
            lock (gate) Execute("CREATE TABLE IF NOT EXISTS local_dialogue_v1(id INTEGER PRIMARY KEY CHECK(id=1),payload TEXT NOT NULL CHECK(length(payload) BETWEEN 1 AND 2048))");
        }

        internal DialogueOptions ReadDialogue()
        {
            EnsureDialogue();
            return Query("SELECT payload FROM local_dialogue_v1 WHERE id=1", null, stmt => {
                var parts = UnprotectConversation(ReadText(stmt,0),2048,256).Split('\n');
                var options = new DialogueOptions();
                if (parts.Length != 3 || !Int32.TryParse(parts[0],out options.Depth) || !Int32.TryParse(parts[1],out options.CheckIn))
                    throw new InvalidDataException("Invalid dialogue options.");
                options.Address = parts[2];
                options.Validate();
                return options;
            }).SingleOrDefault() ?? new DialogueOptions();
        }

        internal void SaveDialogue(DialogueOptions options)
        {
            options.Validate();
            EnsureDialogue();
            var value = ProtectConversation(options.Depth + "\n" + options.CheckIn + "\n" + options.Address);
            if (!Update("INSERT OR REPLACE INTO local_dialogue_v1(id,payload) VALUES(1,?1)",stmt => BindText(stmt,1,value)))
                throw new InvalidDataException("Couldn't save conversation settings.");
        }
    }
}
