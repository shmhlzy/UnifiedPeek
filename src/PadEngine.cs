using System;
using System.IO;

namespace TrackpadForceClick
{
    // The gesture and its paired feedback live on the input thread, even if
    // the tray is busy rendering. Never accept a device handle from the tray.
    internal sealed class PadEngine
    {
        private sealed class Profile
        {
            internal ClickProfile Preset;
            internal int Threshold, Rise, Ceiling, Strength, Release;
            internal bool Custom;

            internal static Profile Parse(int[] message, int i)
            {
                int mode=message[i];
                if (mode>=0 && mode<=6)
                {
                    var p=ClickProfile.Preset(mode%4,mode>=4);
                    return new Profile { Preset=p, Threshold=p.Threshold, Rise=p.Rise, Ceiling=p.PressureCeiling };
                }
                bool custom=mode==-2;
                var value=new Profile { Custom=custom, Threshold=message[i+1], Rise=message[i+2],
                    Ceiling=custom ? 253 : 255, Strength=message[i+3], Release=message[i+4] };
                if ((!custom && mode!=-1) || value.Threshold<1 || value.Threshold>value.Ceiling ||
                    value.Rise<1 || value.Rise>(custom ? 189 : 100) || value.Strength<1 || value.Strength>100 ||
                    value.Release<0 || value.Release>100) throw new InvalidDataException();
                return value;
            }
        }

        private readonly Haptics haptics;
        private readonly Gesture gesture=new Gesture();
        private Profile usb, bluetooth, held;
        private PadFrame last;
        private int epoch, serial, flags, lastTest, lastReport, peak;
        private bool fired, tested, gap;
        internal bool Waiting { get { return gesture.WaitingForHeldContact; } }

        internal PadEngine(Haptics output) { haptics=output; }

        internal void Cancel(bool block)
        {
            gesture.Reset(block && last!=null && last.Button ? last.Device : IntPtr.Zero);
            held=null;
            fired=gap=false;
            haptics.Cancel();
        }

        internal void Command(int[] m, int now)
        {
            if (m==null || m.Length!=PadWire.Words) throw new InvalidDataException();
            if (m[0]==PadWire.Configure)
            {
                if (m[1]==0 || (m[2]&~3)!=0) throw new InvalidDataException();
                var a=Profile.Parse(m,3);
                var b=Profile.Parse(m,8);
                if (epoch!=m[1] || flags!=m[2]) Cancel(true);
                usb=a; bluetooth=b; flags=m[2]; epoch=m[1];
                return;
            }
            if (epoch==0) throw new InvalidDataException();
            if ((m[0]==PadWire.Reset || m[0]==PadWire.Resume) && m[1]!=0)
            {
                Cancel(m[0]==PadWire.Reset);
                if (m[0]==PadWire.Resume) last=null;
                epoch=m[1];
                return;
            }
            if (m[0]!=PadWire.Presented && m[0]!=PadWire.Test) throw new InvalidDataException();
            if (m[1]!=epoch) return;
            if (m[0]==PadWire.Presented)
            {
                if (flags==2 && m[2]==serial && !fired && held!=null && gesture.IsDeep && !Waiting) Fire();
                return;
            }
            if (last==null || last.Button || (tested && unchecked((uint)(now-lastTest))<200)) return;
            tested=true; lastTest=now;
            Profile p=last.Bluetooth ? bluetooth : usb;
            if (p.Preset!=null) haptics.FireWave(p.Preset.DeepPress,last.Bluetooth,last.Device);
            else haptics.Fire(p.Strength,last.Bluetooth,last.Device);
        }

        private void Fire()
        {
            fired=true;
            gesture.HoldThroughContactGap();
            if (held.Preset==null) haptics.FirePress(held.Strength,last.Bluetooth,last.Device);
            else haptics.FirePressWave(held.Preset.DeepPress,last.Bluetooth,last.Device);
        }

        internal int[] Frame(PadFrame f,int x,int y,int now)
        {
            if (epoch==0 || (gesture.Device!=IntPtr.Zero && gesture.Device!=f.Device)) return null;
            bool changed=last==null || last.Device!=f.Device || last.Button!=f.Button;
            if (f.Button) peak=changed ? f.Pressure : Math.Max(peak,f.Pressure);
            last=f;
            var profile=held ?? (f.Bluetooth ? bluetooth : usb);
            var action=flags==0 ? GestureAction.None : gesture.UpdateAt(f,profile.Threshold,profile.Rise,
                x,y,now,profile.Ceiling,profile.Custom);
            if (action==GestureAction.Down)
            {
                ++serial;
                haptics.Cancel(); fired=false; held=profile;
            }
            else if (action==GestureAction.Deep && (flags&1)!=0) Fire();
            else if (action==GestureAction.DeepRelease && fired)
            {
                if (held.Preset!=null) haptics.FireReleaseWave(held.Preset.DeepRelease,f.Bluetooth,f.Device);
                else haptics.FireRelease(held.Release,f.Bluetooth,f.Device);
            }
            else if (action==GestureAction.Cancelled || action==GestureAction.Up) Cancel(f.Button);
            if (action==GestureAction.None && !changed && Waiting==gap && unchecked((uint)(now-lastReport))<30) return null;
            return Snapshot(action,x,y,now);
        }

        internal int[] Timeout(int now)
        {
            if (!gesture.ExpireHeldContact(now)) return null;
            Cancel(true);
            return Snapshot(GestureAction.Cancelled,0,0,now);
        }

        internal int[] DeviceChanged(bool? connected)
        {
            Cancel(false); last=null;
            var m=new int[PadWire.Words];
            m[0]=PadWire.Devices; m[1]=epoch; m[2]=connected.HasValue ? (connected.Value ? 2 : 1) : 0;
            return m;
        }

        private int[] Snapshot(GestureAction action,int x,int y,int now)
        {
            lastReport=now; gap=Waiting;
            long device=last.Device.ToInt64();
            return new int[] { (int)action,epoch,serial,now,x,y,(int)device,(int)(device>>32),
                last.Pressure,last.Count,(last.Button ? PadWire.Button : 0)|(last.Bluetooth ? PadWire.Bluetooth : 0)|
                (gesture.IsDeep ? PadWire.Deep : 0)|(gap ? PadWire.Gap : 0),0,0,0,0,peak };
        }
    }
}
