#if (UNITY_STANDALONE || UNITY_EDITOR)

using System;
using System.Collections;
using System.Collections.Generic;
using System.Reflection;

using UnityEngine;
using UnityEngine.Events;

namespace Swole.API.Unity.Animation
{
    public class DynamicAnimationProperties : MonoBehaviour
    {
        [Serializable]
        public struct PropertyCreator
        {
            public string name;
            [Tooltip("Optional group. Grouped properties are sorted to the front of the list, together with the other properties of the same group.")]
            public string group;
            public UnityEngine.Object objectReference;
            public string propertyName;

            public bool overrideDefaultValue;
            public float defaultValue;

            public UnityEvent<float> OnValueChange;
        }

        public delegate float GetPropertyValueDelegate();
        public delegate void SetPropertyValueDelegate(float value);
        [NonAnimatable]
        public class Property
        {
            public string name;
            public string displayName;
            public string DisplayName => string.IsNullOrWhiteSpace(displayName) ? name : displayName;

            public float defaultValue;
            private float localValue;
            public void Init()
            {
                localValue = defaultValue;
            }

            [NonSerialized]
            private int index;
            public int Index
            {
                get => index;
                set => index = value;
            }

            protected GetPropertyValueDelegate getValue;
            public void SetGetter(GetPropertyValueDelegate getValue) => this.getValue = getValue;
            public float GetValue() => getValue == null ? localValue : getValue();
            public float GetDefaultValue() => defaultValue;

            protected SetPropertyValueDelegate setValue;
            public void SetSetter(SetPropertyValueDelegate setValue) => this.setValue = setValue;
            public void SetValue(float value)
            {
                if (setValue == null)
                {
                    localValue = value;
                }
                else
                {
                    setValue.Invoke(value);
                }
                OnValueChange?.Invoke(value); 

                if (listeners != null)
                {
                    foreach(var list in listeners.Values)
                    {
                        foreach(var listener in list) listener.Invoke(value); 
                    }
                }
            }

            public UnityEvent<float> OnValueChange;

            private Dictionary<string, List<SetPropertyValueDelegate>> listeners; 

            public void Listen(string listenId, SetPropertyValueDelegate listener)
            {
                if (string.IsNullOrWhiteSpace(listenId) || listener == null) return;

                if (listeners == null) listeners = new Dictionary<string, List<SetPropertyValueDelegate>>();
                if (!listeners.TryGetValue(listenId, out List<SetPropertyValueDelegate> list))
                {
                    list = new List<SetPropertyValueDelegate>();
                    listeners[listenId] = list;
                }

                list.Add(listener);
            }
            public void StopListening(string listenId, SetPropertyValueDelegate listener)
            {
                if (string.IsNullOrWhiteSpace(listenId) || listener == null || listeners == null) return;

                if (listeners.TryGetValue(listenId, out List<SetPropertyValueDelegate> list))
                {
                    list.RemoveAll(i => ReferenceEquals(i, listener));
                }
            }
            public void ClearListeners(string listenId)
            {
                if (string.IsNullOrWhiteSpace(listenId) || listeners == null) return;

                if (listeners.TryGetValue(listenId, out List<SetPropertyValueDelegate> list))
                {
                    list.Clear();
                }
            }
            public void ClearAllListeners()
            {
                if (listeners == null) return;
                listeners.Clear();
            }
        }

#if UNITY_EDITOR
        [SerializeField]
#endif
        protected bool sortCreatorsByGroup;

        protected void OnValidate()
        {
            if (sortCreatorsByGroup)
            {
                sortCreatorsByGroup = false;
                SortPropertyCreatorsByGroup(); 
            }

        }

        [SerializeField]
        protected PropertyCreator[] creators;
        public void AddPropertyCreator(PropertyCreator creator)
        {
            creators = (PropertyCreator[])creators.Add(creator);
        }

        [SerializeField, Tooltip("Shared creator assets. Their creators are added before the local creators. A local creator with the same name overrides a shared one, and earlier assets take priority over later ones.")]
        protected DynamicAnimationPropertyCreators[] sharedCreators;

        /// <summary>Combines the shared creator assets and the local creators, removing duplicate names (local creators take priority).</summary>
        public List<PropertyCreator> GatherPropertyCreators()
        {
            var result = new List<PropertyCreator>();
            var indices = new Dictionary<string, int>();

            void Add(PropertyCreator creator, bool overrideExisting)
            {
                if (string.IsNullOrWhiteSpace(creator.name)) return;
                if (indices.TryGetValue(creator.name, out int index))
                {
                    if (overrideExisting) result[index] = creator;
                    return;
                }
                indices[creator.name] = result.Count;
                result.Add(creator);
            }

            if (sharedCreators != null)
            {
                foreach (var asset in sharedCreators)
                {
                    if (asset == null || asset.creators == null) continue;
                    foreach (var creator in asset.creators) Add(creator, false);
                }
            }
            if (creators != null)
            {
                foreach (var creator in creators) Add(creator, true);
            }

            return result;
        }

        protected const int MinGroupNameLength = 3;

        private static int GetCommonPrefixLength(string a, string b)
        {
            if (string.IsNullOrEmpty(a) || string.IsNullOrEmpty(b)) return 0;

            int maxLength = Math.Min(a.Length, b.Length);
            int length = 0;
            while (length < maxLength && a[length] == b[length]) length++;

            return length;
        }

        /// <summary>
        /// Sorts the property creators array so that properties sharing a common starting sequence of at least
        /// <see cref="MinGroupNameLength"/> characters are grouped together sequentially. The shared starting
        /// sequence between two properties is determined by comparing them character by character, adding matching
        /// characters until a mismatch is found; the matched portion becomes the group name for that pair.
        /// </summary>
        public void SortPropertyCreatorsByGroup()
        {
            creators = SortPropertyCreatorsByGroup(creators);
        }

        /// <summary>Returns a sorted copy of the given creators. See <see cref="SortPropertyCreatorsByGroup()"/>.</summary>
        public static PropertyCreator[] SortPropertyCreatorsByGroup(PropertyCreator[] source)
        {
            if (source == null || source.Length <= 1) return source; 

            var grouped = new List<PropertyCreator>();
            var sorted = new List<PropertyCreator>();
            foreach (var creator in source)
            {
                if (string.IsNullOrWhiteSpace(creator.group)) sorted.Add(creator);
                else grouped.Add(creator);
            }

            grouped.Sort((a, b) =>
            {
                int groupCompare = string.CompareOrdinal(a.group.Trim(), b.group.Trim());
                return groupCompare != 0 ? groupCompare : string.CompareOrdinal(a.name ?? string.Empty, b.name ?? string.Empty);
            });
            sorted.Sort((a, b) => string.CompareOrdinal(a.name ?? string.Empty, b.name ?? string.Empty));

            string currentGroupName = null;
            for (int i = 0; i < sorted.Count; i++)
            {
                string name = sorted[i].name ?? string.Empty;

                if (currentGroupName != null && name.StartsWith(currentGroupName, StringComparison.Ordinal))
                {
                    // still part of the current group
                }
                else
                {
                    currentGroupName = null;
                }

                if (i < sorted.Count - 1)
                {
                    string nextName = sorted[i + 1].name ?? string.Empty;
                    int commonPrefixLength = GetCommonPrefixLength(name, nextName);

                    if (currentGroupName != null) commonPrefixLength = Math.Min(commonPrefixLength, currentGroupName.Length);

                    if (commonPrefixLength >= MinGroupNameLength)
                    {
                        currentGroupName = name.Substring(0, commonPrefixLength);
                    }
                    else
                    {
                        currentGroupName = null;
                    }
                }
            }

            sorted.InsertRange(0, grouped);
            return sorted.ToArray();
        }

        [NonSerialized]
        protected List<Property> properties = new List<Property>();
        public int PropertyCount => properties.Count;
        public Property GetPropertyUnsafe(int index) => properties[index];
        public Property GetProperty(int index)
        {
            if (index < 0 || index >= properties.Count) return null; 
            return GetPropertyUnsafe(index);
        }
        /// <summary>
        /// Removes a property without moving any other property, because consumers (the animator's property states, character scripts) cache property indices.
        /// The slot is left as an unnamed placeholder.
        /// </summary>
        public void RemoveProperty(int index)
        {
            if (index < 0 || index >= properties.Count) return;

            var removed = properties[index];
            if (removed == null || removed.Index < 0) return;

            if (propertiesLookup != null && removed.name != null && propertiesLookup.TryGetValue(removed.name, out int mappedIndex) && mappedIndex == index) propertiesLookup.Remove(removed.name);

            removed.ClearAllListeners();
            removed.Index = -1;

            if (index == properties.Count - 1)
            {
                properties.RemoveAt(index);
            }
            else
            {
                var placeholder = new Property();
                placeholder.Init();
                placeholder.Index = index;
                properties[index] = placeholder;
            }
        }
        public void RemoveProperty(Property prop)
        {
            if (prop == null) return;

            RemoveProperty(properties.IndexOf(prop));
        }

        [NonSerialized]
        protected Dictionary<string, int> propertiesLookup;

        public int IndexOf(string propertyName)
        {
            if (!initialized) Initialize();
            if (propertiesLookup.TryGetValue(propertyName, out var index)) return index;
            return -1;
        }

        public float GetValueUnsafe(int propertyIndex) => properties[propertyIndex].GetValue();
        public float GetValue(int propertyIndex)
        {
            if (propertyIndex < 0 || propertyIndex >= properties.Count) return 0f;
            return GetValueUnsafe(propertyIndex);
        }

        public float GetDefaultValueUnsafe(int propertyIndex) => properties[propertyIndex].GetDefaultValue(); 
        public float GetDefaultValue(int propertyIndex)
        {
            if (propertyIndex < 0 || propertyIndex >= properties.Count) return 0f;
            return GetDefaultValueUnsafe(propertyIndex); 
        }

        public void SetValueUnsafe(int propertyIndex, float value) => properties[propertyIndex].SetValue(value); 
        public void SetValue(int propertyIndex, float value)
        {
            if (propertyIndex < 0 || propertyIndex >= properties.Count) return; 
            SetValueUnsafe(propertyIndex, value);
        }

        [NonSerialized]
        protected bool initialized;
        public bool IsInitialized => initialized;

        public void Initialize()
        {
            if (initialized) return;

            initialized = true;

            var allCreators = GatherPropertyCreators();
            if (allCreators.Count > 0)
            {
                foreach (var creator in allCreators)
                {
                    var prop = new Property();
                    prop.name = creator.name;

                    if (creator.objectReference != null)
                    {

                        var refType = creator.objectReference.GetType();
                        FieldInfo fieldInfo = refType.GetField(creator.propertyName);
                        PropertyInfo propInfo = null;
                        if (fieldInfo == null) propInfo = refType.GetProperty(creator.propertyName);
                        if (propInfo == null)
                        {
                            swole.LogError($"Could not locate field or property '{creator.propertyName}' in type '{(refType == null ? "null" : refType.Name)}' for dynamic animation property '{creator.name}'");
                            continue;
                        }

                        Type valueType = fieldInfo == null ? fieldInfo.FieldType : propInfo.PropertyType;

                        if (typeof(float).IsAssignableFrom(valueType))
                        {
                            if (fieldInfo == null)
                            {
                                prop.SetGetter(() =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetGetter(null);
                                        return 0f;
                                    }
                                    else
                                    {
                                        return (float)propInfo.GetValue(creator.objectReference);
                                    }
                                });

                                prop.SetSetter((float val) =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetSetter(null);
                                    }
                                    else
                                    {
                                        propInfo.SetValue(creator.objectReference, val);

                                    }
                                });

                                prop.defaultValue = prop.GetValue();
                            }
                            else
                            {
                                prop.SetGetter(() =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetGetter(null);
                                        return 0f;
                                    }
                                    else
                                    {
                                        return (float)fieldInfo.GetValue(creator.objectReference);
                                    }
                                });

                                prop.SetSetter((float val) =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetSetter(null);
                                    }
                                    else
                                    {
                                        fieldInfo.SetValue(creator.objectReference, val);

                                    }
                                });

                                prop.defaultValue = prop.GetValue();
                            }
                        }
                        else if (typeof(int).IsAssignableFrom(valueType))
                        {
                            if (fieldInfo == null)
                            {
                                prop.SetGetter(() =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetGetter(null);
                                        return 0f;
                                    }
                                    else
                                    {
                                        return (float)propInfo.GetValue(creator.objectReference);
                                    }
                                });

                                prop.SetSetter((float val) =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetSetter(null);
                                    }
                                    else
                                    {
                                        propInfo.SetValue(creator.objectReference, (int)val);

                                    }
                                });

                                prop.defaultValue = prop.GetValue();
                            }
                            else
                            {
                                prop.SetGetter(() =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetGetter(null);
                                        return 0f;
                                    }
                                    else
                                    {
                                        return (float)fieldInfo.GetValue(creator.objectReference);
                                    }
                                });

                                prop.SetSetter((float val) =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetSetter(null);
                                    }
                                    else
                                    {
                                        fieldInfo.SetValue(creator.objectReference, (int)val);

                                    }
                                });

                                prop.defaultValue = prop.GetValue();
                            }
                        }
                        else if (typeof(bool).IsAssignableFrom(valueType))
                        {
                            if (fieldInfo == null)
                            {
                                prop.SetGetter(() =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetGetter(null);
                                        return 0f;
                                    }
                                    else
                                    {
                                        return ((bool)propInfo.GetValue(creator.objectReference)) ? 1f : 0f;
                                    }
                                });

                                prop.SetSetter((float val) =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetSetter(null);
                                    }
                                    else
                                    {
                                        propInfo.SetValue(creator.objectReference, val > 0);

                                    }
                                });

                                prop.defaultValue = prop.GetValue();
                            }
                            else
                            {
                                prop.SetGetter(() =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetGetter(null);
                                        return 0f;
                                    }
                                    else
                                    {
                                        return ((bool)fieldInfo.GetValue(creator.objectReference)) ? 1f : 0f;
                                    }
                                });

                                prop.SetSetter((float val) =>
                                {
                                    if (creator.objectReference == null)
                                    {
                                        prop.SetSetter(null);
                                    }
                                    else
                                    {
                                        fieldInfo.SetValue(creator.objectReference, val > 0);

                                    }
                                });

                                prop.defaultValue = prop.GetValue();
                            }
                        }
                    }
                    else
                    {
                        prop.defaultValue = creator.defaultValue;
                    }

                    if (creator.overrideDefaultValue) prop.defaultValue = creator.defaultValue;
                    prop.Init();

                    prop.OnValueChange = creator.OnValueChange;

                    properties.Add(prop);
                }
            }

            propertiesLookup = new Dictionary<string, int>();
            for (int a = 0; a < properties.Count; a++)
            {
                var prop = properties[a];
                prop.Index = a;
                propertiesLookup[prop.name] = a;
            }
        }

        protected virtual void Awake()
        {
            Initialize();
        }

        public Property CreateProperty(string name, GetPropertyValueDelegate getValue, SetPropertyValueDelegate setValue, float defaultValue = 0, string displayName = null)
        {
            if (!initialized) Initialize(); 

            var prop = new Property(); 

            prop.name = name;
            prop.displayName = displayName;
            prop.SetGetter(getValue);
            prop.SetSetter(setValue);

            prop.defaultValue = defaultValue;

            var index = properties.Count;
            prop.Index = index;
            properties.Add(prop);
            propertiesLookup[prop.name] = index; 

            Debug.Log("Created dynamic animation property: " + name + " at index " + index); 

            return prop;
        }
    }
}

#endif