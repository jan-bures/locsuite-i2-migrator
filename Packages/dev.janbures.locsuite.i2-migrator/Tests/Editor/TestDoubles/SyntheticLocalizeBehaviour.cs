using UnityEngine;

namespace LocSuite.I2Migrator.Editor.Tests.TestDoubles
{
    /// <summary>
    /// Clean-room MonoBehaviour test double matching I2 serialized field names inside the Editor
    /// test assembly only (never shipped in production code or referencing I2 assemblies).
    /// </summary>
    public sealed class SyntheticLocalizeBehaviour : MonoBehaviour
    {
        public string mTerm = string.Empty;
        public string mTermSecondary = string.Empty;
        public string PrimaryTermModifier = string.Empty;
        public SyntheticLocalizeStubAsset.LocalizeCallBackShape LocalizeCallBack =
            new SyntheticLocalizeStubAsset.LocalizeCallBackShape();
        public bool CorrectRTL;
        public bool mLocalizeOnAwake = true;
        public string FinalTerm = string.Empty;
    }
}
