using System;
using System.IO;
using System.Runtime.InteropServices;
using System.Security.Principal;
using Microsoft.Win32;

namespace EdgeDock
{
    public static class StartupManager
    {
        public const string RunKeyPath = @"Software\Microsoft\Windows\CurrentVersion\Run";

        public static string GetTaskName(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName)) return "_FastStart";
            return appName.Trim() + "_FastStart";
        }

        public static bool IsFastTaskActive(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName)) return false;

            object serviceObj = null;
            object rootObj = null;
            object taskObj = null;
            try
            {
                Type svcType = Type.GetTypeFromProgID("Schedule.Service");
                if (svcType == null) return false;

                serviceObj = Activator.CreateInstance(svcType);
                dynamic service = serviceObj;
                service.Connect();

                rootObj = service.GetFolder("\\");
                dynamic root = rootObj;

                taskObj = root.GetTask(GetTaskName(appName));
                if (taskObj == null) return false;

                dynamic task = taskObj;
                return Convert.ToBoolean(task.Enabled);
            }
            catch (COMException)
            {
                return false;
            }
            catch (Exception)
            {
                return false;
            }
            finally
            {
                ReleaseComObject(taskObj);
                ReleaseComObject(rootObj);
                ReleaseComObject(serviceObj);
            }
        }

        public static bool IsEnabled(string appName)
        {
            if (string.IsNullOrWhiteSpace(appName)) return false;
            if (IsFastTaskActive(appName)) return true;
            return HasLegacyRunValue(appName);
        }

        public static bool SetEnabled(string appName, string exePath, bool enabled)
        {
            if (string.IsNullOrWhiteSpace(appName)) return false;

            if (enabled)
            {
                if (string.IsNullOrWhiteSpace(exePath)) return false;

                if (TryRegisterFastLogonTask(appName, exePath))
                {
                    DeleteLegacyRunValue(appName);
                    return true;
                }

                return TrySetLegacyRunValue(appName, exePath);
            }
            else
            {
                bool taskOk = TryDeleteFastLogonTask(appName);
                bool runOk = DeleteLegacyRunValue(appName);
                return taskOk && runOk;
            }
        }

        public static void MigrateLegacyRunKey(string appName, string exePath)
        {
            if (string.IsNullOrWhiteSpace(appName) || string.IsNullOrWhiteSpace(exePath)) return;
            if (HasLegacyRunValue(appName) && !IsFastTaskActive(appName))
            {
                SetEnabled(appName, exePath, true);
            }
        }

        private static bool TryRegisterFastLogonTask(string appName, string exePath)
        {
            object serviceObj = null;
            object rootObj = null;
            object tdObj = null;
            object regInfoObj = null;
            object principalObj = null;
            object triggersObj = null;
            object triggerObj = null;
            object settingsObj = null;
            object actionsObj = null;
            object actionObj = null;
            object registeredObj = null;

            try
            {
                Type svcType = Type.GetTypeFromProgID("Schedule.Service");
                if (svcType == null) return false;

                serviceObj = Activator.CreateInstance(svcType);
                dynamic service = serviceObj;
                service.Connect();

                rootObj = service.GetFolder("\\");
                dynamic root = rootObj;

                tdObj = service.NewTask(0);
                dynamic td = tdObj;

                regInfoObj = td.RegistrationInfo;
                dynamic regInfo = regInfoObj;
                regInfo.Description = appName + " Fast Logon Startup";

                string userId;
                using (WindowsIdentity id = WindowsIdentity.GetCurrent())
                {
                    userId = id != null ? id.Name : Environment.UserName;
                }
                principalObj = td.Principal;
                dynamic principal = principalObj;
                principal.UserId = userId;
                principal.LogonType = 3; // TASK_LOGON_INTERACTIVE_TOKEN
                principal.RunLevel = 0;  // TASK_RUNLEVEL_LUA

                triggersObj = td.Triggers;
                dynamic triggers = triggersObj;
                triggerObj = triggers.Create(9); // TASK_TRIGGER_LOGON
                dynamic trigger = triggerObj;
                trigger.Id = "LogonTrigger";
                trigger.UserId = userId;
                trigger.Delay = "PT0S";
                trigger.Enabled = true;

                settingsObj = td.Settings;
                dynamic settings = settingsObj;
                settings.DisallowStartIfOnBatteries = false;
                settings.StopIfGoingOnBatteries = false;
                settings.ExecutionTimeLimit = "PT0S";
                settings.Priority = 7;
                settings.StartWhenAvailable = true;
                settings.Enabled = true;
                settings.AllowDemandStart = true;

                actionsObj = td.Actions;
                dynamic actions = actionsObj;
                actionObj = actions.Create(0); // TASK_ACTION_EXEC
                dynamic action = actionObj;
                string cleanExe = (exePath ?? string.Empty).Replace("\"", string.Empty);
                action.Path = "\"" + cleanExe + "\"";
                action.Arguments = "--autostart";
                string workDir = string.IsNullOrEmpty(cleanExe) ? null : Path.GetDirectoryName(cleanExe);
                if (!string.IsNullOrEmpty(workDir))
                {
                    action.WorkingDirectory = workDir;
                }

                registeredObj = root.RegisterTaskDefinition(
                    GetTaskName(appName),
                    td,
                    6,    // TASK_CREATE_OR_UPDATE
                    null,
                    null,
                    3,    // TASK_LOGON_INTERACTIVE_TOKEN
                    null);

                return true;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseComObject(registeredObj);
                ReleaseComObject(actionObj);
                ReleaseComObject(actionsObj);
                ReleaseComObject(settingsObj);
                ReleaseComObject(triggerObj);
                ReleaseComObject(triggersObj);
                ReleaseComObject(principalObj);
                ReleaseComObject(regInfoObj);
                ReleaseComObject(tdObj);
                ReleaseComObject(rootObj);
                ReleaseComObject(serviceObj);
            }
        }

        private static bool TryDeleteFastLogonTask(string appName)
        {
            object serviceObj = null;
            object rootObj = null;
            try
            {
                Type svcType = Type.GetTypeFromProgID("Schedule.Service");
                if (svcType == null) return true;

                serviceObj = Activator.CreateInstance(svcType);
                dynamic service = serviceObj;
                service.Connect();

                rootObj = service.GetFolder("\\");
                dynamic root = rootObj;
                root.DeleteTask(GetTaskName(appName), 0);
                return true;
            }
            catch (FileNotFoundException)
            {
                return true;
            }
            catch (COMException ex)
            {
                uint hr = (uint)ex.ErrorCode;
                if (hr == 0x80070002 || hr == 0x80070003) return true; // ERROR_FILE_NOT_FOUND / ERROR_PATH_NOT_FOUND
                return false;
            }
            catch
            {
                return false;
            }
            finally
            {
                ReleaseComObject(rootObj);
                ReleaseComObject(serviceObj);
            }
        }

        private static bool HasLegacyRunValue(string appName)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, false))
                {
                    if (key == null) return false;
                    return key.GetValue(appName) != null;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool TrySetLegacyRunValue(string appName, string exePath)
        {
            try
            {
                string cleanExe = (exePath ?? string.Empty).Replace("\"", string.Empty);
                using (RegistryKey key = Registry.CurrentUser.CreateSubKey(RunKeyPath))
                {
                    if (key == null) return false;
                    key.SetValue(appName, "\"" + cleanExe + "\" --autostart", RegistryValueKind.String);
                    return true;
                }
            }
            catch
            {
                return false;
            }
        }

        private static bool DeleteLegacyRunValue(string appName)
        {
            try
            {
                using (RegistryKey key = Registry.CurrentUser.OpenSubKey(RunKeyPath, true))
                {
                    if (key != null && key.GetValue(appName) != null)
                    {
                        key.DeleteValue(appName, false);
                    }
                }
                return true;
            }
            catch
            {
                return false;
            }
        }

        private static void ReleaseComObject(object obj)
        {
            if (obj != null && Marshal.IsComObject(obj))
            {
                try
                {
                    Marshal.FinalReleaseComObject(obj);
                }
                catch
                {
                }
            }
        }
    }
}
