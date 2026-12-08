using UnityEngine;

namespace Bootman.Game
{
    /// <summary>Entry point of the standalone RedDoorBeerPong scene.</summary>
    public class BeerPongBoot : MonoBehaviour
    {
        public BeerPongDirector Director { get; private set; }
        void Start() { Director = BeerPongDirector.Open(transform, Vector3.zero, (System.Action)null, standalone: true); }
    }
}
