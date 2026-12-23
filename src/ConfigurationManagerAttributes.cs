using System;
using BepInEx.Configuration;

/// <summary>
/// Display hints for Configuration Manager, which finds this by class and field name. Nothing here
/// needs that mod to be installed, and none of it affects the config file.
/// </summary>
internal sealed class ConfigurationManagerAttributes
{
    public string Category, DispName;
    public int? Order;
    public bool? Browsable, IsAdvanced, HideSettingName, HideDefaultButton;
    public Action<ConfigEntryBase> CustomDrawer;
}
