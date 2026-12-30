using System;
using System.Text.RegularExpressions;
using System.Windows.Forms;
using Hermes.Core;

namespace Hermes.Desktop
{
    internal sealed partial class MainWindow
    {
        private RevisionRound practice;
        private readonly Random quizGenerator=new Random();
        private Action<string> updateRound;
        private DateTime quizUntil;

        private void StartRound(int index,CommandSource source)
        {
            practice=new RevisionRound(index,quizGenerator);
            SpeakRound(practice.Prompt,source);
        }
        private void SpeakRound(string line,CommandSource source)
        {
            quizUntil=DateTime.UtcNow.AddMinutes(4);
            if(updateRound!=null)updateRound(line);
            ReportLocalReply(line,source);
        }
        private void EndRound(CommandSource source)
        {
            string score=practice==null?"":practice.Score;
            practice=null;
            quizUntil=DateTime.MinValue;
            if(updateRound!=null)updateRound(score);
            ReportLocalReply("Round finished. "+score,source);
        }
        private const string MissingSubject="I haven’t got an offline question on that subject. Try a broader one, such as science, fiction or engineering.";
        private void ResetRound()
        {
            practice=null;
            quizUntil=DateTime.MinValue;
            if(updateRound!=null)updateRound("");
        }
        private void RevisionPage(ToolSheet sheet)
        {
            sheet.Section("Topic");
            var topic=sheet.Choice("Quiz topic",RevisionRound.Topics);
            var subject=sheet.Field("Or enter a subject","",70);
            sheet.Label("Try fiction, astronomy or Muay Thai. Leave blank to use the engineering topic above.");
            var question=sheet.Readout("Revision question",91);
            sheet.Label("Speak the answer, type it here or say “Give me a hint”.");
            var answer=sheet.Field("My answer","",90);
            Action<string> doAction=text=>{
                if(practice==null){sheet.Note("Start a round first.");return;}
                Study(text,CommandSource.Desktop);
            };
            sheet.Line(sheet.Button("Start round",()=>{
                    if(subject.Text.Trim().Length==0)StartRound(topic.SelectedIndex,CommandSource.Desktop);
                    else
                    {
                        var next=RevisionRound.Start(subject.Text.Trim(),quizGenerator);
                        if(next==null){ResetRound();sheet.Note(MissingSubject);return;}
                        practice=next;
                        SpeakRound(practice.Prompt,CommandSource.Desktop);
                    }
                }),
                sheet.Button("Check answer",()=>doAction("answer "+answer.Text)),
                sheet.Button("Hint",()=>doAction("give me a hint")),
                sheet.Button("Show working",()=>doAction("show working")),
                sheet.Button("Next question",()=>doAction("next question")),
                sheet.Button("Finish round",()=>doAction("finish round")));
            answer.KeyDown+=(s,e)=>{if(e.KeyCode==Keys.Enter){e.SuppressKeyPress=true;doAction("answer "+answer.Text);}};
            sheet.Section("Working");
            var reply=sheet.Readout("Worked answer",104);
            sheet.Label("Use Read replies for spoken questions. After four quiet minutes, bare numbers go back to normal chat. This round is kept until you finish or quit.");
            updateRound=message=>{
                if(practice!=null)
                {
                    if(practice.Trivia)subject.Text=practice.SubjectName;
                    else {topic.SelectedIndex=practice.Topic;subject.Clear();}
                }
                string title=practice==null?"Select a topic and start a round.":"Question "+practice.Asked+"    ·    "+practice.Prompt;
                if(title!=question.Text)answer.Clear();
                question.Text=title;
                reply.Text=practice!=null && message==practice.Prompt?"":message;
                sheet.Note(practice==null?"Choose a topic or say “Quiz me on mechanics”.":practice.Score);
            };
            sheet.Disposed+=delegate {updateRound=null;};
            updateRound(practice==null?"":practice.Feedback);
        }
        private void Study(string text,CommandSource source)
        {
            switch(text)
            {
                case "next question":case "another question":case "skip question":case "skip this question":
                    if(practice.SingleQuestion)
                    {
                        SpeakRound("That’s my only offline question on this subject. Try a broader topic or ask for the answer.",source);
                        break;
                    }
                    practice.Next();SpeakRound(practice.Prompt,source);break;
                case "give me a hint":case "hint":case "quiz hint":case "i need a hint":
                    SpeakRound(practice.Marked?practice.Working:practice.Hint,source);break;
                case "repeat the question":case "repeat question":case "resume revision":case "continue quiz":
                    SpeakRound(practice.Prompt,source);break;
                case "quiz score":case "what's my score":case "what is my score":case "how am i doing":
                    SpeakRound(practice.Score,source);break;
                case "show working":case "show the working":case "show me the working":case "explain the answer":
                case "i don't know":case "reveal answer":case "what's the answer":case "what is the answer":case "show answer":
                    SpeakRound(practice.Mark("",true),source);break;
                case "end quiz":case "finish round":case "end revision":case "finish quiz":case "stop revision":case "end the quiz":
                case "stop quiz":case "stop the quiz":case "finish the quiz":
                    EndRound(source);break;
                default:SpeakRound(practice.Mark(text,false),source);break;
            }
        }
        private void RevisionRequest(string prompt,CommandSource source,ref bool handled)
        {
            RunRevision(prompt,source,ref handled);
            if(handled && assistant!=null && practice!=null)
                assistant.Engine.NoteRevision(prompt,lastReply);
        }
        private void RunRevision(string prompt,CommandSource source,ref bool handled)
        {
            string q=prompt.ToLowerInvariant();
            var start=Regex.Match(q,@"^(?:quiz me(?: on| about)?|test me on|(?:give me |start )?(?:a |the )?quiz (?:on|about)|start (?:a |the )?(?:revision|engineering) (?:quiz|session|round)|start revision)(?: (.+))?$");
            if(start.Success)
            {
                var next=RevisionRound.Start(start.Groups[1].Value,quizGenerator);
                if(next==null)
                {
                    // Never let Repeat or Continue revive the previous subject.
                    // A custom quiz can still reach ordinary local chat if enabled.
                    ResetRound();
                    if(assistant!=null && assistant.Engine.CanAskLocalModel)return;
                    handled=true;
                    ReportLocalReply(MissingSubject,source);
                    return;
                }
                handled=true;
                practice=next;
                SpeakRound(practice.Prompt,source);return;
            }
            if(practice==null)
            {
                if((q=="continue quiz" || q=="resume revision") && !assistant.Engine.CanAskLocalModel)
                {
                    handled=true;
                    ReportLocalReply("There’s no active round. Say “Quiz me on mechanics” or choose another subject.",source);
                }
                return;
            }
            if(q=="resume revision" || q=="continue quiz" || q=="end revision" || q=="finish round" || q=="stop revision" ||
                Regex.IsMatch(q,@"^(?:end|finish|stop) (?:the )?quiz$"))
            {handled=true;Study(q,source);return;}
            if(DateTime.UtcNow>=quizUntil)return;
            if(Regex.IsMatch(q,@"^(?:(?:next|another|skip|skip this|repeat|repeat the) question|(?:give me a |quiz |i need a )?hint|show (?:me the |the )?working|i don't know|reveal answer|show answer|explain the answer|what(?:'s| is) (?:the answer|my score)|quiz score|how am i doing)$"))
            {handled=true;Study(q,source);return;}
            if(practice.Marked)
            {
                if(q=="how did you get that" || q=="explain that answer" || q=="why is that")
                {handled=true;SpeakRound(practice.Working,source);}
                return;
            }
            if(practice.Trivia)
            {
                // A free-form answer needs an explicit marker unless it exactly
                // matches. Unrelated commands must still reach their owner.
                if(Regex.IsMatch(q,@"^(?:my |the )?answer (?:is )?.+") || practice.CorrectText(q))
                {handled=true;Study(q,source);}
                return;
            }
            int value;string unit;
            if(RevisionRound.Number(q,out value,out unit) && RevisionRound.QuizUnit(unit))
            {handled=true;Study(q,source);}
        }
    }
}
