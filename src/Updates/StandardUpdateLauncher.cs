using System;
using System.Globalization;
using System.IO;
using SurfacePenPeek;

namespace TrackpadForceClick
{
    // Only launch this package via the interactive desktop. The child independently
    // verifies the session arguments, user and non-elevated role before it can install.
    internal static class StandardUpdateLauncher
    {
        internal static string Arguments(string session,int owner)
        {
            if(!UpdatePackage.ValidId(session) || owner<0)throw new ArgumentException("无效的更新会话。");
            return UpdateRunner.WindowArg+" "+session+" "+LoginStartup.CurrentSid()+" "+owner.ToString(CultureInfo.InvariantCulture);
        }

        internal static bool ReadArguments(string[] args,string sid,out int owner)
        {
            owner=0;
            return args.Length==4 && args[0]==UpdateRunner.WindowArg && UpdatePackage.ValidId(args[1]) &&
                args[2]==sid && int.TryParse(args[3],NumberStyles.None,CultureInfo.InvariantCulture,out owner) && owner>=0;
        }

#if CHECKS
        internal static void Open(string session,bool standalone=false)
        {
            string executable=PortableData.Executable;
            SettingsFile.VerifyPath(executable,true);
            if(!File.Exists(executable))throw new FileNotFoundException("找不到原便携包中的程序。");
            ShellSelection.OpenUpdateWindow(session,standalone ? 0 : UpdateRunner.Pid);
        }
#endif
    }
}
