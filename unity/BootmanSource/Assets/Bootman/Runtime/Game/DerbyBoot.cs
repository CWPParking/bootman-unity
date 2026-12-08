using UnityEngine;

namespace Bootman.Game
{
    /// <summary>Entry point of a standalone HomeRunDerby scene.</summary>
    public class DerbyBoot : MonoBehaviour
    {
        public DerbyDirector Director { get; private set; }
        void Start() { Director = DerbyDirector.Open(transform, Vector3.zero, null, standalone: true); }
    }
}
