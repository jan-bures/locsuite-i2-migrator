using System;
using System.Collections.Generic;
using UnityEngine;

namespace LocSuite.I2Migrator.Editor.Tests.TestDoubles
{
    /// <summary>
    /// Clean-room ScriptableObject double whose serialized field names mirror the public I2
    /// Localize shape. It lives in the Editor test assembly, so no test script ever enters
    /// TestProject/Assets and no I2 assembly is required.
    /// </summary>
    public sealed class SyntheticLocalizeStubAsset : ScriptableObject
    {
        public string mTerm = string.Empty;
        public string mTermSecondary = string.Empty;
        public string PrimaryTermModifier = string.Empty;
        public LocalizeCallBackShape LocalizeCallBack = new LocalizeCallBackShape();
        public bool CorrectRTL;
        public bool mLocalizeOnAwake = true;
        public string FinalTerm = string.Empty;

        [Serializable]
        public sealed class LocalizeCallBackShape
        {
            public PersistentCallList m_PersistentCalls = new PersistentCallList();
        }

        [Serializable]
        public sealed class PersistentCallList
        {
            public List<PersistentCallShape> m_Calls = new List<PersistentCallShape>();
        }

        [Serializable]
        public sealed class PersistentCallShape
        {
            public UnityEngine.Object m_Target;
            public string m_MethodName = string.Empty;
        }
    }
}
