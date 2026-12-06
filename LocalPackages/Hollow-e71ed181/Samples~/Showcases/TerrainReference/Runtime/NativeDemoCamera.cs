using UnityEngine;
using UnityEngine.InputSystem;
namespace TerrainAuthoring.ReferenceSamples
{
    public sealed class NativeDemoCamera : MonoBehaviour
    {
        public bool autoOrbit=true;
        public string title="Yūgen Terrain — Native Reference";
        float elapsed,startAngle,targetAngle;bool turning;
        public bool Turning=>turning;
        public void Step(int direction)
        {if(turning)return;startAngle=transform.localEulerAngles.y;targetAngle=startAngle+Mathf.Sign(direction)*45;elapsed=0;turning=true;}
        public void Advance(float delta)
        {
            if(turning)
            {elapsed+=delta;float t=Mathf.Clamp01(elapsed/.5f),e=t<.5f?4*t*t*t:1-Mathf.Pow(-2*t+2,3)/2;transform.localRotation=Quaternion.Euler(0,Mathf.LerpUnclamped(startAngle,targetAngle,e),0);if(t>=1)turning=false;}
            else if(autoOrbit)transform.Rotate(0,15*delta,0,Space.Self);
        }
        void Update()
        {
            var keyboard=Keyboard.current;
            if(keyboard!=null)
            {if(keyboard.qKey.wasPressedThisFrame)Step(-1);else if(keyboard.eKey.wasPressedThisFrame)Step(1);if(keyboard.rKey.wasPressedThisFrame)autoOrbit=!autoOrbit;}
            Advance(Time.deltaTime);
        }
        void OnGUI()
        {
            var width=Mathf.Min(430,Screen.width-24);GUI.Box(new Rect(12,12,width,66),title+"\nQ / E  Rotate 45°     R  Auto orbit: "+(autoOrbit?"On":"Off"));
        }
    }
}
