using TerrainAuthoring;
using UnityEngine;
using UnityEngine.InputSystem;
namespace PixelDemo
{
    public sealed class TerrainDemoControls : MonoBehaviour
    {
        public Vector3 home;
        public string title="TERRAIN AUTHORING";
        public MeshTerrain[] terrains;
        void Update()
        {
            var k=Keyboard.current;if(!Application.isPlaying||k==null)return;
            var camera=Camera.main;if(camera)
            {
                Vector3 right=camera.transform.right;right.y=0;right.Normalize();Vector3 forward=Vector3.Cross(right,Vector3.up);
                transform.position+=(right*((k.dKey.isPressed?1:0)-(k.aKey.isPressed?1:0))+forward*((k.wKey.isPressed?1:0)-(k.sKey.isPressed?1:0)))*Time.deltaTime*10;
            }
            if(k.rKey.wasPressedThisFrame)transform.position=home;
            if(k.gKey.wasPressedThisFrame)foreach(var t in terrains)if(t)t.grassEnabled=!t.grassEnabled;
        }
        void OnGUI()
        {
            if(!Application.isPlaying)return;
            GUI.Box(new Rect(16,16,500,76),title+"\nWASD pan · Right-drag orbit · Scroll zoom · R reset · G grass\nTerrain is authored and saved in Edit Mode.");
        }
    }
}
