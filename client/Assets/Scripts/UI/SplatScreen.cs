// Splat Viewer - the in-world Social Splat screen.
//
// Shows the same page the HUD's media prim shows (socialsplat.online/hud-screen): the site's home,
// with the viewer's HUD in its SL area. It is drawn into a 540x960 RenderTexture, exactly the size the
// media prim uses, so the site serves its phone layout. The phone skin artwork stays a plain texture
// around it (SK_Screen), which is yours to replace - this script never touches it.
using UnityEngine;

namespace SplatViewer.UI
{
    [RequireComponent(typeof(MeshRenderer))]
    public sealed class SplatScreen : MonoBehaviour
    {
        public string Site = "https://www.socialsplat.online";
        public string Page = "/hud-screen";
        public RenderTexture Target;
        public Material ScreenMaterial;      // SK_Screen: the phone skin + this texture in the middle
        public int Width = 540;              // the HUD prim's own size, so the site uses its mobile layout
        public int Height = 960;

        public string Url => Site + Page;
        public bool Visible => gameObject.activeSelf;

        public void Show() => gameObject.SetActive(true);

        public void Hide() => gameObject.SetActive(false);

        public void Navigate(string path)
        {
            Page = path.StartsWith("/") ? path : "/" + path;
            // The embedded view loads Url; the HUD's one-time ticket is requested the same way the
            // in-world screen asks for it, so no key ever appears in the address.
            SendMessage("OnNavigate", Url, SendMessageOptions.DontRequireReceiver);
        }

        void Awake()
        {
            if (Target)
            {
                Target.width = Width;
                Target.height = Height;
            }
            if (ScreenMaterial && Target) ScreenMaterial.SetTexture("_ScreenTex", Target);
        }
    }
}
