using System;
using System.Collections.Generic;
using UnityEngine;

namespace Swole.API.Unity.Worlds
{
    /// <summary>
    /// Attach to any collider/object to define its surface tags.
    /// </summary>
    public class SurfaceTagProvider : MonoBehaviour
    {
        [Tooltip("Tags describing this surface (e.g., 'Metal', 'Grate', 'Hollow').")]
        public List<string> tags = new List<string>();

        [Tooltip("If true, stops the sampler from also adding PhysicsMaterial or Renderer material names.")]
        public bool overrideImplicitTags = true;
    }
}
