#if (UNITY_STANDALONE || UNITY_EDITOR)

using UnityEngine;

namespace Swole.API.Unity.Animation
{
    /// <summary>
    /// A shared list of <see cref="DynamicAnimationProperties.PropertyCreator"/>s that can be referenced by multiple <see cref="DynamicAnimationProperties"/> components.
    /// Note: object references in an asset can only point to other assets, not scene/prefab objects. Use local creators for those.
    /// </summary>
    [CreateAssetMenu(fileName = "DynamicAnimationPropertyCreators", menuName = "Swole/Animation/Dynamic Animation Property Creators")]
    public class DynamicAnimationPropertyCreators : ScriptableObject
    {
        public DynamicAnimationProperties.PropertyCreator[] creators;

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

        public void SortPropertyCreatorsByGroup()
        {
            creators = DynamicAnimationProperties.SortPropertyCreatorsByGroup(creators);
        }
    }
}

#endif
