using System;
using System.IO;
using System.Linq;
using System.Text.RegularExpressions;
using System.Web.Script.Serialization;

namespace Hermes.Storage
{
    internal sealed class MissionNotices
    {
        public bool Paused {get;set;}
        public bool OnLaunch {get;set;}
        public bool Completion {get;set;}
        public bool Agenda {get;set;}
        public int Minute {get;set;}
        public bool Quiet {get;set;}
        public int From {get;set;}
        public int Until {get;set;}
        public string LastDay {get;set;}
        public MissionNotices() {Minute=8*60;From=22;Until=7;}
        internal bool Allowed(DateTime now)
        {
            if(Paused)return false;
            int h=now.Hour;
            return !Quiet || (From<Until ? h<From||h>=Until : h<From&&h>=Until);
        }
        internal bool Due(DateTime now,string date)
        {
            return Agenda && Allowed(now) && LastDay!=date && now.Hour*60+now.Minute==Minute;
        }
        internal void Check()
        {
            if(From<0||From>23||Until<0||Until>23||Minute<0||Minute>1439||Quiet&&From==Until||
                LastDay!=null&&!Regex.IsMatch(LastDay,@"\A\d{4}-\d\d-\d\d\z"))
                throw new InvalidDataException("Choose distinct start and end hours.");
        }
        internal MissionNotices Copy(){return (MissionNotices)MemberwiseClone();}
    }
    // Checkpoints hold only generated directory keys and content fingerprints.
    // Neither a saved executable, a tool argument nor an absolute path is accepted.
    internal sealed class PackRecord
    {
        public string[] Entries {get;set;}
        public PackRecord(){Entries=new string[0];}
        internal void Check()
        {
            if(Entries==null || Entries.Length>3 ||
                Entries.Any(x=>x==null || !Regex.IsMatch(x,@"\Acad-[a-f0-9]{32}:[A-F0-9]{320}\z")) ||
                Entries.Select(x=>x.Substring(0,36)).Distinct().Count()!=Entries.Length)
                throw new InvalidDataException("Invalid model checkpoint.");
        }
    }

    internal sealed partial class SettingsStore
    {
        private void EnsureMissionStore()
        {
            lock(gate)Execute("CREATE TABLE IF NOT EXISTS mission_notes_v1(id INTEGER PRIMARY KEY CHECK(id IN (1,2)),payload TEXT NOT NULL CHECK(length(payload) BETWEEN 1 AND 12288))");
        }
        private T MissionRead<T>(int id) where T:class,new()
        {
            EnsureMissionStore();
            var data=Query("SELECT payload FROM mission_notes_v1 WHERE id="+id,null,row=>ReadText(row,0));
            if(data.Count==0)return new T();
            var result=new JavaScriptSerializer{RecursionLimit=5}.Deserialize<T>(UnprotectConversation(data[0],12288,4096));
            if(result==null)throw new InvalidDataException("Incomplete job record.");
            return result;
        }
        private void MissionWrite(int id,object data)
        {
            EnsureMissionStore();
            string body=ProtectConversation(new JavaScriptSerializer().Serialize(data));
            if(!Update("INSERT OR REPLACE INTO mission_notes_v1(id,payload) VALUES("+id+",?1)",s=>BindText(s,1,body)))
                throw new InvalidDataException("Cannot save job record.");
        }
        internal MissionNotices ReadMissionNotices() { var p=MissionRead<MissionNotices>(1); p.Check();return p; }
        internal void SaveMissionNotices(MissionNotices value) {value.Check();MissionWrite(1,value);}
        internal PackRecord ReadPack() { var p=MissionRead<PackRecord>(2);p.Check();return p; }
        internal void SavePack(PackRecord checkpoint) {checkpoint.Check();MissionWrite(2,checkpoint);}
    }
}
