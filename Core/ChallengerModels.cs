using System;
using System.Collections.Generic;

namespace KartRiderChallengerTool.Core
{
    public enum SubStageKind
    {
        Shadow = 1,   // 对决 (X_1)
        Tracing = 2,  // 追击 (X_2)
        Escape = 3    // 逃脱 (X_3)
    }

    public sealed class SubStageConfig
    {
        public int StageNumber { get; set; }
        public SubStageKind Kind { get; set; }
        public string RootTag
        {
            get
            {
                switch (Kind)
                {
                    case SubStageKind.Shadow: return "Shadow";
                    case SubStageKind.Tracing: return "Tracing";
                    case SubStageKind.Escape: return "Escape";
                    default: return "Shadow";
                }
            }
        }

        public string KsvName => string.Format("challenger{0}_{1}", StageNumber, (int)Kind);

        public string TrackId { get; set; } = string.Empty;
        public int Laps { get; set; } = 2;
        public string CharacterName { get; set; } = string.Empty;
        public int KartId { get; set; } = 1108;
        public int CharacterId { get; set; } = 44;
        public int UniformId { get; set; } = 0;
        public int ColorId { get; set; } = 10;
        public int DyeId { get; set; } = 8;
        public int Level { get; set; } = 0;
        public int Distance { get; set; } = 60;
        public int StartOffset { get; set; } = 0;

        // 当前包内（加载时）的 KSV 信息
        public string CurrentKsvMd5 { get; set; } = string.Empty;
        public int CurrentKsvBestTimeMs { get; set; }
        public string CurrentKsvRider { get; set; } = string.Empty;
        /// <summary>该小关当前在 LPK 内的源 KSV 路径（用于调换关卡顺序时无损搬运包内已有录像）。</summary>
        public string SourceKsvRecordPath { get; set; } = string.Empty;

        // 待写入的新 KSV 文件路径（为空表示沿用当前包内 KSV，除非 RevertToOriginal=true）
        public string PendingKsvPath { get; set; } = string.Empty;
        public int PendingKsvBestTimeMs { get; set; }
        public bool RevertToOriginal { get; set; }
        public bool IsModified { get; set; }

        public SubStageConfig Clone()
        {
            return (SubStageConfig)MemberwiseClone();
        }
    }

    public sealed class StageConfig
    {
        public int StageNumber { get; set; }
        public SubStageConfig Sub1 { get; set; } // 对决
        public SubStageConfig Sub2 { get; set; } // 追击
        public SubStageConfig Sub3 { get; set; } // 逃脱

        public bool HasCustomInLpk { get; set; } // 与 Backup 原版相比是否已被改动

        public SubStageConfig[] AllSubs => new[] { Sub1, Sub2, Sub3 };

        public bool HasPendingChanges =>
            (Sub1 != null && (Sub1.IsModified || Sub1.RevertToOriginal || !string.IsNullOrEmpty(Sub1.PendingKsvPath))) ||
            (Sub2 != null && (Sub2.IsModified || Sub2.RevertToOriginal || !string.IsNullOrEmpty(Sub2.PendingKsvPath))) ||
            (Sub3 != null && (Sub3.IsModified || Sub3.RevertToOriginal || !string.IsNullOrEmpty(Sub3.PendingKsvPath)));
    }

    public enum MenuEntryStatus
    {
        Unknown,
        Unlocked,
        Locked,
        NotFound
    }

    public sealed class AppSettings
    {
        public string LastGameDir { get; set; } = string.Empty;
        public string LastKsvDir { get; set; } = string.Empty;
        public bool ShareKsvAcrossSubStages { get; set; } = true;
        public bool AutoFillRiderName { get; set; } = true;
        public bool AutoSyncAppearance { get; set; } = true;
        public string DefaultOpponentPrefix { get; set; } = string.Empty;
    }

    public sealed class PresetDocument
    {
        public int SchemaVersion { get; set; } = 1;
        public string Description { get; set; } = string.Empty;
        public string ExportedAt { get; set; } = string.Empty;
        public List<PresetStageItem> Stages { get; set; } = new List<PresetStageItem>();
    }

    public sealed class PresetStageItem
    {
        public int StageNumber { get; set; }
        public List<PresetSubStageItem> SubStages { get; set; } = new List<PresetSubStageItem>();
    }

    public sealed class PresetSubStageItem
    {
        public int SubIndex { get; set; } // 1, 2, 3
        public string TrackId { get; set; }
        public int Laps { get; set; }
        public string CharacterName { get; set; }
        public int KartId { get; set; }
        public int CharacterId { get; set; }
        public int UniformId { get; set; }
        public int ColorId { get; set; }
        public int DyeId { get; set; }
        public int Distance { get; set; }
        public int StartOffset { get; set; }
        public string KsvPath { get; set; } // 可为相对路径（便携包）或绝对路径
    }
}
