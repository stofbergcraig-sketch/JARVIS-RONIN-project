using System;
using System.IO;
using System.Linq;
using System.Web.Script.Serialization;

namespace Hermes.Storage
{
    internal abstract class PersonalRecord
    {
        internal abstract void Check();
        protected static bool ValidText(string value, int max)
        {
            if(value==null || value.Length>max)return false;
            for(int i=0;i<value.Length;i++)
            {
                char c=value[i];
                if(char.IsControl(c) || (c>='\u2028' && c<='\u202e') || (c>='\u2066' && c<='\u2069'))return false;
                if(!char.IsSurrogate(c))continue;
                if(!char.IsSurrogatePair(value,i))return false;
                i++;
            }
            return true;
        }
        protected static void Ensure(bool valid)
        {
            if(!valid) throw new InvalidDataException("The personal tool record is outside its limits.");
        }
    }

    internal sealed partial class SettingsStore
    {
        // Each tool owns a small, versioned, independently replaceable record. A new
        // install stays untouched on read. No changes to earlier profile schemas.
        private const int PersonalBytes = 524288;
        private static JavaScriptSerializer PersonalSerializer()
        {
            return new JavaScriptSerializer { RecursionLimit=10, MaxJsonLength=PersonalBytes };
        }

        internal T ReadPersonal<T>() where T:PersonalRecord,new()
        {
            lock(gate)
            {
                if(ReadOneInteger("SELECT count(*) FROM sqlite_master WHERE type='table' AND name='personal_tools'")==0)
                    return new T();
                // Reject damaged rows before copying them across the SQLite
                // boundary. A NUL would silently truncate the UTF-16 reader.
                var values=Query("SELECT CASE WHEN typeof(payload)='text' AND length(CAST(payload AS BLOB)) BETWEEN 1 AND ?2 "+
                    "AND instr(payload,char(0))=0 THEN payload END FROM personal_tools WHERE kind=?1 LIMIT 2",
                    stmt=>{BindText(stmt,1,typeof(T).Name);BindInt(stmt,2,PersonalBytes*2);},row=>ReadText(row,0));
                if(values.Count==0) return new T();
                if(values.Count!=1)throw new InvalidDataException("Duplicate personal record.");
                var json=UnprotectConversation(values[0],PersonalBytes*2,PersonalBytes);
                string prefix=typeof(T).Name+"/1\n";
                if(!json.StartsWith(prefix,StringComparison.Ordinal)) throw new InvalidDataException("Unexpected personal record.");
                T value=PersonalSerializer().Deserialize<T>(json.Substring(prefix.Length));
                if(value==null) throw new InvalidDataException("Empty personal record.");
                value.Check();
                return value;
            }
        }

        internal void SavePersonal<T>(T value) where T:PersonalRecord,new()
        {
            value.Check();
            var json=typeof(T).Name+"/1\n"+PersonalSerializer().Serialize(value);
            if(ConversationEncoding.GetByteCount(json)>PersonalBytes) throw new InvalidDataException("Storage limit reached.");
            string payload=ProtectConversation(json);
            lock(gate)
            {
                Execute("CREATE TABLE IF NOT EXISTS personal_tools(kind TEXT NOT NULL PRIMARY KEY,payload TEXT NOT NULL)");
                if(!Update("INSERT OR REPLACE INTO personal_tools(kind,payload) VALUES(?1,?2)",stmt=>{
                    BindText(stmt,1,typeof(T).Name); BindText(stmt,2,payload);
                })) throw new InvalidDataException("Could not update personal tools.");
            }
        }
    }
}
