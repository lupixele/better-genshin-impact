using System;
using Windows.System;
using BetterGenshinImpact.Core.Config;
using BetterGenshinImpact.View.Windows;
using Meziantou.Framework.Win32;
using Wpf.Ui.Violeta.Controls;

namespace BetterGenshinImpact.Helpers.Win32;

public static class MirrorChyanHelper
{
    public static readonly string MirrorChyanCdkAppName = "KachinaInstaller_MirrorChyanCDK_BetterGI";


    public static string? GetCdk()
    {
        var credential = CredentialManagerHelper.ReadCredential(MirrorChyanCdkAppName);
        return credential?.Password;
    }
    
    public static string? GetAndPromptCdk()
    {
        var credential = CredentialManagerHelper.ReadCredential(MirrorChyanCdkAppName);
        if (credential == null || credential.Password == null)
        {
            var cdk = PromptDialog.Prompt("Mirror Jiang is an independent third-party software download platform that provides paid software download acceleration services. \nIf you have Mirror Jiang’s CDK, you can enter it here.",
                "Please enter Mirror Sauce CDK",
                string.Empty,
                new PromptDialogConfig
                {
                    ShowLeftButton = true,
                    LeftButtonText = "Get CDK",
                    LeftButtonClick = (sender, args) =>
                    {
                        OpenMirrorChyanWebsite();
                    }
                }
            );
            if (string.IsNullOrEmpty(cdk))
            {
                Toast.Warning("The input CDK is empty and the operation cannot continue.");
                return null;
            }

            CredentialManagerHelper.SaveCredential(
                MirrorChyanCdkAppName,
                string.Empty,
                cdk,
                string.Empty,
                CredentialPersistence.LocalMachine);
            return cdk;
        }
        else
        {
            return credential.Password;
        }
    }
    
    public static void EditCdk()
    {
        var credential = CredentialManagerHelper.ReadCredential(MirrorChyanCdkAppName);
        var cdk = PromptDialog.Prompt("Mirror Jiang is an independent third-party software download platform that provides paid software download acceleration services. \nIf you have Mirror Jiang’s CDK, you can enter it here.",
            "Modify Mirror Sauce CDK",
            credential?.Password!,
            new PromptDialogConfig
            {
                ShowLeftButton = true,
                LeftButtonText = "Get CDK",
                LeftButtonClick = (sender, args) =>
                {
                    OpenMirrorChyanWebsite();
                }
            }
        );
        if (string.IsNullOrEmpty(cdk))
        {
            DeleteCdk();
        }
        else
        {
            CredentialManagerHelper.SaveCredential(
                MirrorChyanCdkAppName,
                string.Empty,
                cdk,
                string.Empty,
                CredentialPersistence.LocalMachine);
        }
    }

    public static void DeleteCdk()
    {
        CredentialManagerHelper.DeleteCredential(MirrorChyanCdkAppName);
    }
    
    
    private static void OpenMirrorChyanWebsite()
    {
        Launcher.LaunchUriAsync(new Uri($"https://mirrorchyan.com/zh/get-start?source=bgi-{Global.Version}"));
    }
}