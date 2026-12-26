using System;
using UnityEngine;

namespace HumanXR
{
    [Serializable]
    public class BodyPartsCatalog
    {
        public string version;
        public string license;
        public BodyPartSystem[] systems;
        public BodyPartRecord[] parts;

        public static BodyPartsCatalog Load(TextAsset json)
        {
            if (json == null || string.IsNullOrEmpty(json.text)) return null;
            return JsonUtility.FromJson<BodyPartsCatalog>(json.text);
        }

        public BodyPartRecord FindByObjectName(string objectName)
        {
            if (parts == null || string.IsNullOrEmpty(objectName)) return null;
            for (int i = 0; i < parts.Length; i++)
                if (parts[i].objObjectName == objectName) return parts[i];
            return null;
        }

        public BodyPartSystem FindSystem(string id)
        {
            if (systems == null) return null;
            for (int i = 0; i < systems.Length; i++)
                if (systems[i].id == id) return systems[i];
            return null;
        }
    }

    [Serializable]
    public class BodyPartSystem
    {
        public string id;
        public string name;
        public string colorHex;
        public string description;
    }

    [Serializable]
    public class BodyPartRecord
    {
        public string id;
        public string name;
        public string objObjectName;
        public string conceptId;
        public string system;
        public int triangleCount;
        public string description;
    }
}
