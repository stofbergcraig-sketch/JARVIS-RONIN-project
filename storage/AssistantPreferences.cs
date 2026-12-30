using System;
using System.IO;
using Hermes.Core;

namespace Hermes.Storage
{
    internal sealed class AssistantPreferences
    {
        internal ProviderMode Provider;
        internal string OllamaModel = "";
        internal string OpenAiModel = ProviderCatalog.OpenAiDefault;
        internal string GeminiModel = ProviderCatalog.GeminiDefault;
        internal int FreeRequests = 10;
        internal int CloudRequests = 10;
        internal string Voice = "";
        internal int VoiceRate;
        internal bool AdaptiveSpeech;
        internal bool LocalPlanning, PublicSources;
        internal int StartupMode;
        internal bool CalendarDebrief = true;
        internal int VoicePitch;
        internal int VoiceVolume = 100;
        internal bool ReadTypedReplies;
        internal bool CommandsOnly;
        internal bool ReduceMotion;
        internal int ButtonHover;
        internal bool SuggestPause = true, FilmResearch = true, AdvanceFilm = true;
        internal bool HandsFree;
        internal int ChatRoute;
        internal bool ShortWake = true, StrictWake, Patient, DisableReportKey, LightConversation, AutoChat;

        internal string ModelFor(ProviderMode mode)
        {
            switch (mode)
            {
                case ProviderMode.OpenAi: return OpenAiModel;
                case ProviderMode.Gemini: return GeminiModel;
                case ProviderMode.OpenRouterFree: return "openrouter/free";
                case ProviderMode.Ollama: return OllamaModel;
                default: return "";
            }
        }

        internal int RequestLimitFor(ProviderMode mode)
        {
            return mode == ProviderMode.OpenRouterFree ? FreeRequests : CloudRequests;
        }
    }

    internal sealed partial class SettingsStore
    {
        private void MigrateAssistantPreferences()
        {
            Execute("CREATE TABLE assistant_preferences (id INTEGER PRIMARY KEY CHECK(id=1), " +
                "provider INTEGER NOT NULL CHECK(provider IN (0,1,2)), model TEXT NOT NULL CHECK(length(model)<=120), " +
                "free_requests INTEGER NOT NULL CHECK(free_requests BETWEEN 1 AND 50), " +
                "voice TEXT NOT NULL CHECK(length(voice)<=120), rate INTEGER NOT NULL CHECK(rate BETWEEN -5 AND 5), " +
                "read_typed INTEGER NOT NULL CHECK(read_typed IN (0,1)))");
            Execute("INSERT INTO assistant_preferences VALUES(1,0,'',10,'',0,0)");
        }

        private void MigrateReviewPreferences()
        {
            Execute("CREATE TABLE assistant_preferences_v4 (id INTEGER PRIMARY KEY CHECK(id=1), " +
                "provider INTEGER NOT NULL CHECK(provider BETWEEN 0 AND 4), model TEXT NOT NULL CHECK(length(model)<=120), " +
                "free_requests INTEGER NOT NULL CHECK(free_requests BETWEEN 1 AND 50), " +
                "voice TEXT NOT NULL CHECK(length(voice)<=120), rate INTEGER NOT NULL CHECK(rate BETWEEN -5 AND 5), " +
                "read_typed INTEGER NOT NULL CHECK(read_typed IN (0,1)), " +
                "openai_model TEXT NOT NULL CHECK(length(openai_model) BETWEEN 1 AND 100), " +
                "gemini_model TEXT NOT NULL CHECK(length(gemini_model) BETWEEN 1 AND 100), " +
                "cloud_requests INTEGER NOT NULL CHECK(cloud_requests BETWEEN 1 AND 50), " +
                "commands_only INTEGER NOT NULL CHECK(commands_only IN (0,1)), " +
                "reduce_motion INTEGER NOT NULL CHECK(reduce_motion IN (0,1)), " +
                "voice_pitch INTEGER NOT NULL CHECK(voice_pitch BETWEEN -5 AND 5), " +
                "hands_free INTEGER NOT NULL CHECK(hands_free IN (0,1)))");
            Execute("INSERT INTO assistant_preferences_v4 SELECT id,provider,model,free_requests,voice,rate,read_typed,'" +
                ProviderCatalog.OpenAiDefault + "','" + ProviderCatalog.GeminiDefault + "',10,0,0,0,0 FROM assistant_preferences");
            Execute("DROP TABLE assistant_preferences");
            Execute("ALTER TABLE assistant_preferences_v4 RENAME TO assistant_preferences");
            Execute("PRAGMA user_version = 4");
        }

        private void MigrateVoiceVolume()
        {
            Execute("ALTER TABLE assistant_preferences ADD COLUMN voice_volume INTEGER NOT NULL DEFAULT 100 " +
                "CHECK(voice_volume BETWEEN 0 AND 100)");
            Execute("PRAGMA user_version = 5");
        }

        internal AssistantPreferences GetAssistantPreferences()
        {
            var rows = Query("SELECT provider,model,free_requests,voice,rate,read_typed," +
                "openai_model,gemini_model,cloud_requests,commands_only,reduce_motion,voice_pitch,hands_free,voice_volume " +
                "FROM assistant_preferences WHERE id=1", null,
                stmt => new AssistantPreferences
                {
                    Provider = (ProviderMode)Native.sqlite3_column_int64(stmt, 0), OllamaModel = ReadText(stmt, 1),
                    FreeRequests = (int)Native.sqlite3_column_int64(stmt, 2), Voice = RoninIdentity.VoiceLabel(ReadText(stmt, 3)),
                    VoiceRate = (int)Native.sqlite3_column_int64(stmt, 4),
                    ReadTypedReplies = Native.sqlite3_column_int64(stmt, 5) == 1,
                    OpenAiModel = ReadText(stmt, 6), GeminiModel = ReadText(stmt, 7),
                    CloudRequests = (int)Native.sqlite3_column_int64(stmt, 8),
                    CommandsOnly = Native.sqlite3_column_int64(stmt, 9) == 1,
                    ReduceMotion = Native.sqlite3_column_int64(stmt, 10) == 1,
                    VoicePitch = (int)Native.sqlite3_column_int64(stmt, 11),
                    HandsFree = Native.sqlite3_column_int64(stmt, 12) == 1,
                    VoiceVolume = (int)Native.sqlite3_column_int64(stmt, 13)
                });
            if (rows.Count != 1)
                throw new InvalidDataException("Assistant preferences are missing.");
            var result = rows[0];
            long flags = ReadOneInteger("SELECT flags FROM interaction_options WHERE id=1");
            long tools = ReadOneInteger("SELECT options FROM project_tools WHERE id=1");
            result.StartupMode = (int)ReadOneInteger("SELECT mode FROM startup_style WHERE id=1");
            result.CalendarDebrief = ReadOneInteger("SELECT debrief FROM startup_style WHERE id=1") == 1;
            result.LocalPlanning = ReadOneInteger("SELECT enabled FROM local_planning WHERE id=1") == 1;
            result.PublicSources = ReadOneInteger("SELECT enabled FROM public_sources WHERE id=1") == 1;
            result.SuggestPause = (tools & 1) != 0;
            result.FilmResearch = (tools & 2) != 0;
            result.AdvanceFilm = (tools & 4) != 0;
            result.ShortWake = (flags & 1) != 0;
            result.StrictWake = (flags & 2) != 0;
            result.Patient = (flags & 4) != 0;
            result.DisableReportKey = (flags & 8) != 0;
            result.ChatRoute = (int)ReadOneInteger("SELECT preference FROM local_routes WHERE id=1");
            result.AutoChat = ReadOneInteger("SELECT enabled FROM auto_chat WHERE id=1") == 1;
            result.ButtonHover = (int)ReadOneInteger("SELECT COALESCE((SELECT effect FROM button_hover_variant WHERE id=1),effect) FROM button_hover WHERE id=1");
            result.AdaptiveSpeech = ReadOneInteger("SELECT enabled FROM adaptive_speaking WHERE id=1") == 1;
            result.LightConversation = (flags & 16) != 0;
            return result;
        }

        internal void SaveAssistantPreferences(AssistantPreferences value)
        {
            Execute("BEGIN IMMEDIATE");
            try
            {
                SaveVoiceAndProvider(value);
                if (!Update("UPDATE startup_style SET mode=?1,debrief=?2 WHERE id=1", stmt => {
                    BindInt(stmt, 1, value.StartupMode);
                    BindInt(stmt, 2, value.CalendarDebrief ? 1 : 0);
                })) throw new InvalidDataException("Opening preference could not be saved.");
                if (!Update("UPDATE local_planning SET enabled=?1 WHERE id=1", stmt => BindInt(stmt, 1, value.LocalPlanning ? 1 : 0)))
                    throw new InvalidDataException("Local planner setting could not be saved.");
                if (!Update("UPDATE public_sources SET enabled=?1 WHERE id=1", stmt => BindInt(stmt, 1, value.PublicSources ? 1 : 0)))
                    throw new InvalidDataException("Public sources setting could not be saved.");
                int tools = (value.SuggestPause ? 1 : 0) | (value.FilmResearch ? 2 : 0) | (value.AdvanceFilm ? 4 : 0);
                if (!Update("UPDATE project_tools SET options=?1 WHERE id=1", stmt => BindInt(stmt, 1, tools)))
                    throw new InvalidDataException("Project options could not be saved.");
                if (value.ChatRoute<0 || value.ChatRoute>3 ||
                    !Update("UPDATE local_routes SET preference=?1 WHERE id=1",stmt => BindInt(stmt,1,value.ChatRoute)))
                    throw new InvalidDataException("Choose a local conversation route.");
                if (!Update("UPDATE auto_chat SET enabled=?1 WHERE id=1", stmt => BindInt(stmt, 1, value.AutoChat ? 1 : 0)))
                    throw new InvalidDataException("Chat routing could not be saved.");
                if (value.ButtonHover < 0 || value.ButtonHover > 5 ||
                    !Update("UPDATE button_hover SET effect=?1 WHERE id=1", stmt => BindInt(stmt, 1, value.ButtonHover < 3 ? value.ButtonHover : 0)) ||
                    (value.ButtonHover >= 3 && !Update("INSERT INTO button_hover_variant(id,effect) VALUES(1,?1)", stmt=>BindInt(stmt,1,value.ButtonHover))))
                    throw new InvalidDataException("Button animation could not be saved.");
                if (!Update("UPDATE adaptive_speaking SET enabled=?1 WHERE id=1", stmt => BindInt(stmt, 1, value.AdaptiveSpeech ? 1 : 0)))
                    throw new InvalidDataException("Adaptive speech could not be saved.");
                int flags = (value.ShortWake ? 1 : 0) | (value.StrictWake ? 2 : 0) |
                    (value.Patient ? 4 : 0) | (value.DisableReportKey ? 8 : 0) | (value.LightConversation ? 16 : 0);
                if (!Update("UPDATE interaction_options SET flags=?1 WHERE id=1", stmt => BindInt(stmt, 1, flags)))
                    throw new InvalidDataException("Interaction settings could not be saved.");
                Execute("COMMIT");
            }
            catch { Execute("ROLLBACK"); throw; }
        }

        private void SaveVoiceAndProvider(AssistantPreferences value)
        {
            if (!Update("UPDATE assistant_preferences SET provider=?1,model=?2,free_requests=?3,voice=?4,rate=?5,read_typed=?6," +
                "openai_model=?7,gemini_model=?8,cloud_requests=?9,commands_only=?10,reduce_motion=?11,voice_pitch=?12,hands_free=?13," +
                "voice_volume=?14 WHERE id=1",
                stmt =>
                {
                    BindInt(stmt, 1, (int)value.Provider);
                    BindText(stmt, 2, value.OllamaModel);
                    BindInt(stmt, 3, value.FreeRequests);
                    BindText(stmt, 4, RoninIdentity.VoiceId(value.Voice));
                    BindInt(stmt, 5, value.VoiceRate);
                    BindInt(stmt, 6, value.ReadTypedReplies ? 1 : 0);
                    BindText(stmt, 7, value.OpenAiModel);
                    BindText(stmt, 8, value.GeminiModel);
                    BindInt(stmt, 9, value.CloudRequests);
                    BindInt(stmt, 10, value.CommandsOnly ? 1 : 0);
                    BindInt(stmt, 11, value.ReduceMotion ? 1 : 0);
                    BindInt(stmt, 12, value.VoicePitch);
                    BindInt(stmt, 13, value.HandsFree ? 1 : 0);
                    BindInt(stmt, 14, value.VoiceVolume);
                }))
                throw new InvalidDataException("Assistant preferences could not be saved.");
        }
    }
}
