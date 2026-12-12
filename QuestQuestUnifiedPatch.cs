using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text;
using BepInEx;
using HarmonyLib;
using TMPro;

namespace QuestQuestLocalization
{
    [BepInPlugin("com.questquest.chs.patch", "QuestQuest Chinese Patch", "1.1.0")]
    public class QuestQuestChinesePatch : BaseUnityPlugin
    {
        private static Harmony _harmony;
        private static TMP_FontAsset _primaryCnFont;
        private static TMP_FontAsset _backupCnFont;
        private static HashSet<int> _patchedFontIds = new HashSet<int>();
        private static UnityEngine.Font _markerOsFont;
        private static string _pendingTtfPath;
        private static MethodInfo _loadFaceFromPathMethod;
        private static bool _fontEngineHooked = false;

        private static Dictionary<string, string> _exactDict = new Dictionary<string, string>(StringComparer.Ordinal);
        private static Dictionary<string, string> _normDict = new Dictionary<string, string>(StringComparer.Ordinal);
        private static Dictionary<string, HashSet<string>> _reverseZhToEn = new Dictionary<string, HashSet<string>>(StringComparer.OrdinalIgnoreCase);

#if MOD_TROLLBRIDGE
        private static Dictionary<string, string> _tbText = new Dictionary<string, string>(StringComparer.Ordinal);
        private static Dictionary<string, List<string>> _tbVocab = new Dictionary<string, List<string>>(StringComparer.OrdinalIgnoreCase);
        private static Dictionary<string, string> _tbVars = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private static FieldInfo _gsmInputFieldInfo;
        private static HashSet<int> _unlockedInputIds = new HashSet<int>();
#endif

#if MOD_PIXELCRUSHERS
        private static FieldInfo _dropSlotNameField;
#endif

        void Awake()
        {
            ClearDoorstopEnvVars();
            _harmony = new Harmony("com.questquest.chs.patch");
            try
            {
                LoadTextDicts();
#if MOD_LAUNCHER
                UnityEngine.PlayerPrefs.SetString("LauncherLanguage", "en");
                StartCoroutine(ForceLauncherEnglishSourceLocale());
#endif
#if MOD_TROLLBRIDGE
                UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.On;
                LoadTrollBridgeTsv();
                PatchTrollBridge();
#endif
#if MOD_PIXELCRUSHERS
                PatchPixelCrushers();
#endif
                SetupDynamicFonts();
                TMPro_EventManager.TEXT_CHANGED_EVENT.Add(new Action<UnityEngine.Object>(OnTmpTextChanged));
                UnityEngine.SceneManagement.SceneManager.sceneLoaded += OnSceneLoaded;
                Logger.LogInfo("[QuestQuestCHS] v1.1.0 Ready. Dict entries: " + _exactDict.Count);
            }
            catch (Exception ex)
            {
                Logger.LogError("[QuestQuestCHS] Awake error: " + ex.ToString());
            }
        }

        private static void ClearDoorstopEnvVars()
        {
            try
            {
                IDictionary env = Environment.GetEnvironmentVariables();
                List<string> keys = new List<string>();
                foreach (DictionaryEntry de in env)
                {
                    if (de.Key != null)
                    {
                        string k = de.Key.ToString();
                        if (k.StartsWith("DOORSTOP", StringComparison.OrdinalIgnoreCase))
                            keys.Add(k);
                    }
                }
                for (int i = 0; i < keys.Count; i++) Environment.SetEnvironmentVariable(keys[i], null);
            }
            catch { }
        }

#if MOD_LAUNCHER
        private IEnumerator ForceLauncherEnglishSourceLocale()
        {
            Type lsType = AccessTools.TypeByName("UnityEngine.Localization.Settings.LocalizationSettings");
            if (lsType == null) yield break;
            PropertyInfo pAvail = lsType.GetProperty("AvailableLocales", BindingFlags.Public | BindingFlags.Static);
            PropertyInfo pSel = lsType.GetProperty("SelectedLocale", BindingFlags.Public | BindingFlags.Static);
            if (pAvail == null || pSel == null) yield break;

            for (int frame = 0; frame < 300; frame++)
            {
                try
                {
                    object avail = pAvail.GetValue(null, null);
                    if (avail != null)
                    {
                        PropertyInfo pLocales = avail.GetType().GetProperty("Locales");
                        IList list = pLocales != null ? (pLocales.GetValue(avail, null) as IList) : null;
                        if (list != null && list.Count > 0)
                        {
                            for (int i = 0; i < list.Count; i++)
                            {
                                object loc = list[i];
                                if (loc == null) continue;
                                string s = loc.ToString();
                                bool isEn = s.IndexOf("(en)", StringComparison.OrdinalIgnoreCase) >= 0 || s.StartsWith("English", StringComparison.OrdinalIgnoreCase);
                                if (!isEn)
                                {
                                    PropertyInfo pId = loc.GetType().GetProperty("Identifier");
                                    object idObj = pId != null ? pId.GetValue(loc, null) : null;
                                    PropertyInfo pCode = idObj != null ? idObj.GetType().GetProperty("Code") : null;
                                    string code = pCode != null ? (pCode.GetValue(idObj, null) as string) : "";
                                    if (!string.IsNullOrEmpty(code) && code.StartsWith("en", StringComparison.OrdinalIgnoreCase)) isEn = true;
                                }
                                if (isEn)
                                {
                                    pSel.SetValue(null, loc, null);
                                    yield break;
                                }
                            }
                        }
                    }
                }
                catch { }
                yield return null;
            }
        }
#endif

        private void OnSceneLoaded(UnityEngine.SceneManagement.Scene scene, UnityEngine.SceneManagement.LoadSceneMode mode)
        {
            InjectAllLoadedFonts();
#if MOD_TROLLBRIDGE
            UnlockAllSceneInputFields();
#endif
        }

        private static void OnTmpTextChanged(UnityEngine.Object obj)
        {
            TMP_Text tmp = obj as TMP_Text;
            if (tmp != null && tmp.font != null) EnsureFontFallback(tmp.font);
        }

        private void SetupDynamicFonts()
        {
            string primaryTtf = Path.Combine(Paths.PluginPath, "YangRenDongZhuShiTi-2.ttf");
            string winFonts = Environment.GetFolderPath(Environment.SpecialFolder.Fonts);
            string backupTtf = Path.Combine(winFonts, "msyh.ttc");
            if (!File.Exists(backupTtf)) backupTtf = Path.Combine(winFonts, "msyh.ttf");
            if (!File.Exists(backupTtf)) backupTtf = Path.Combine(winFonts, "simhei.ttf");

            if (File.Exists(primaryTtf)) _primaryCnFont = CreateTmpFont(primaryTtf, "YangRenDong_SDF");
            if (File.Exists(backupTtf)) _backupCnFont = CreateTmpFont(backupTtf, "WinBackup_SDF");

            if (_primaryCnFont != null && _backupCnFont != null)
            {
                if (_primaryCnFont.fallbackFontAssetTable == null)
                    _primaryCnFont.fallbackFontAssetTable = new List<TMP_FontAsset>();
                if (!_primaryCnFont.fallbackFontAssetTable.Contains(_backupCnFont))
                    _primaryCnFont.fallbackFontAssetTable.Add(_backupCnFont);
            }
            InjectAllLoadedFonts();
        }

        private TMP_FontAsset CreateTmpFont(string fontPath, string assetName)
        {
            TMP_FontAsset created = null;
            try
            {
                MethodInfo[] ms = typeof(TMP_FontAsset).GetMethods(BindingFlags.Public | BindingFlags.Static);
                MethodInfo best = null;
                int maxLen = -1;
                for (int i = 0; i < ms.Length; i++)
                {
                    if (ms[i].Name != "CreateFontAsset") continue;
                    ParameterInfo[] ps = ms[i].GetParameters();
                    if (ps.Length >= 1 && ps[0].ParameterType == typeof(string) && ps.Length > maxLen)
                    {
                        best = ms[i];
                        maxLen = ps.Length;
                    }
                }
                if (best != null)
                {
                    ParameterInfo[] ps = best.GetParameters();
                    object[] args = new object[ps.Length];
                    for (int i = 0; i < ps.Length; i++)
                    {
                        string pn = ps[i].Name.ToLowerInvariant();
                        string pt = ps[i].ParameterType.Name;
                        if (i == 0) args[i] = fontPath;
                        else if (pn.Contains("face")) args[i] = 0;
                        else if (pn.Contains("point") || pn.Contains("size")) args[i] = 64;
                        else if (pn.Contains("padding")) args[i] = 6;
                        else if (pt == "GlyphRenderMode") args[i] = Enum.Parse(ps[i].ParameterType, "SDFAA");
                        else if (pn.Contains("width") || pn.Contains("height")) args[i] = 2048;
                        else if (pt == "AtlasPopulationMode") args[i] = Enum.Parse(ps[i].ParameterType, "Dynamic");
                        else if (ps[i].ParameterType == typeof(bool)) args[i] = true;
                        else if (ps[i].HasDefaultValue) args[i] = ps[i].DefaultValue;
                        else args[i] = ps[i].ParameterType.IsValueType ? Activator.CreateInstance(ps[i].ParameterType) : null;
                    }
                    created = best.Invoke(null, args) as TMP_FontAsset;
                }
            }
            catch { }

            if (created == null)
            {
                try
                {
                    EnsureFontEngineHook();
                    if (_markerOsFont == null) _markerOsFont = new UnityEngine.Font("Arial");
                    _pendingTtfPath = fontPath;
                    created = TMP_FontAsset.CreateFontAsset(_markerOsFont);
                    _pendingTtfPath = null;
                }
                catch { _pendingTtfPath = null; }
            }

            if (created != null)
            {
                created.name = assetName;
                created.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
                UnityEngine.Object.DontDestroyOnLoad(created);
                if (created.material == null || created.material.shader == null)
                {
                    TMP_FontAsset[] all = UnityEngine.Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
                    for (int i = 0; i < all.Length; i++)
                    {
                        if (all[i] != created && all[i] != null && all[i].material != null && all[i].material.shader != null)
                        {
                            UnityEngine.Material mat = new UnityEngine.Material(all[i].material.shader);
                            mat.mainTexture = created.atlasTexture;
                            created.material = mat;
                            break;
                        }
                    }
                }
                if (created.material != null)
                {
                    created.material.hideFlags = UnityEngine.HideFlags.HideAndDontSave;
                    UnityEngine.Object.DontDestroyOnLoad(created.material);
                }
                if (created.atlasTextures != null)
                {
                    for (int i = 0; i < created.atlasTextures.Length; i++)
                    {
                        if (created.atlasTextures[i] != null)
                        {
                            created.atlasTextures[i].hideFlags = UnityEngine.HideFlags.HideAndDontSave;
                            UnityEngine.Object.DontDestroyOnLoad(created.atlasTextures[i]);
                        }
                    }
                }
            }
            return created;
        }

        private void EnsureFontEngineHook()
        {
            if (_fontEngineHooked) return;
            _fontEngineHooked = true;
            Type feType = Type.GetType("UnityEngine.TextCore.LowLevel.FontEngine, UnityEngine.TextCoreFontEngineModule");
            if (feType == null) return;
            MethodInfo[] ms = feType.GetMethods(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name != "LoadFontFace") continue;
                ParameterInfo[] ps = ms[i].GetParameters();
                if (ps.Length >= 1 && ps[0].ParameterType == typeof(string) && _loadFaceFromPathMethod == null)
                    _loadFaceFromPathMethod = ms[i];
            }
            MethodInfo pre = typeof(QuestQuestChinesePatch).GetMethod("LoadFontFace_Prefix", BindingFlags.NonPublic | BindingFlags.Static);
            for (int i = 0; i < ms.Length; i++)
            {
                if (ms[i].Name == "LoadFontFace" && ms[i].GetParameters().Length >= 1 && ms[i].GetParameters()[0].ParameterType == typeof(UnityEngine.Font))
                    _harmony.Patch(ms[i], new HarmonyMethod(pre), null, null, null, null);
            }
        }

        private static bool LoadFontFace_Prefix(UnityEngine.Font __0, ref int __result)
        {
            if (!string.IsNullOrEmpty(_pendingTtfPath) && __0 == _markerOsFont && _loadFaceFromPathMethod != null)
            {
                int plen = _loadFaceFromPathMethod.GetParameters().Length;
                object[] args = plen == 1 ? new object[] { _pendingTtfPath } : (plen == 2 ? new object[] { _pendingTtfPath, 64 } : new object[] { _pendingTtfPath, 64, 0 });
                __result = Convert.ToInt32(_loadFaceFromPathMethod.Invoke(null, args));
                return false;
            }
            return true;
        }

        private static void EnsureFontFallback(TMP_FontAsset font)
        {
            TMP_FontAsset top = (_primaryCnFont != null) ? _primaryCnFont : _backupCnFont;
            if (top == null || font == null || font == _primaryCnFont || font == _backupCnFont) return;
            int id = font.GetInstanceID();
            if (_patchedFontIds.Contains(id)) return;
            _patchedFontIds.Add(id);
            if (font.fallbackFontAssetTable == null) font.fallbackFontAssetTable = new List<TMP_FontAsset>();
            if (!font.fallbackFontAssetTable.Contains(top)) font.fallbackFontAssetTable.Insert(0, top);
        }

        private static void InjectAllLoadedFonts()
        {
            TMP_FontAsset top = (_primaryCnFont != null) ? _primaryCnFont : _backupCnFont;
            if (top == null) return;
            try
            {
                List<TMP_FontAsset> gList = TMP_Settings.fallbackFontAssets;
                if (gList != null && !gList.Contains(top)) gList.Insert(0, top);
            }
            catch { }
            TMP_FontAsset[] all = UnityEngine.Resources.FindObjectsOfTypeAll<TMP_FontAsset>();
            for (int i = 0; i < all.Length; i++) EnsureFontFallback(all[i]);
        }

        private static string NormalizeKey(string s)
        {
            if (string.IsNullOrEmpty(s)) return "";
            return s.Trim().Replace("\r\n", "\n").Replace('\u2019', '\'').Replace('\u2018', '\'').Replace('\u201c', '"').Replace('\u201d', '"');
        }

        private static string UnescapeTxt(string s)
        {
            return s.Replace("%3D", "=").Replace("%3d", "=").Replace("\\r\\n", "\n").Replace("\\n", "\n").Replace("\\r", "\r");
        }

        private void LoadTextDicts()
        {
            string dir = Path.Combine(Paths.BepInExRootPath, @"Translation\zh\Text");
            if (!Directory.Exists(dir)) return;
            string[] files = Directory.GetFiles(dir, "*.txt", SearchOption.AllDirectories);
            for (int f = 0; f < files.Length; f++)
            {
                if (Path.GetFileName(files[f]).StartsWith("_AutoGenerated")) continue;
                string[] lines = File.ReadAllLines(files[f], Encoding.UTF8);
                for (int i = 0; i < lines.Length; i++)
                {
                    string line = lines[i].TrimEnd('\r', '\n');
                    string trimmed = line.Trim();
                    if (trimmed.Length == 0 || trimmed.StartsWith("//") || trimmed.StartsWith("#") || trimmed.StartsWith("r:\"") || trimmed.StartsWith("sr:\"")) continue;
                    int eq = line.IndexOf('=');
                    if (eq <= 0) continue;
                    string k = UnescapeTxt(line.Substring(0, eq));
                    string v = UnescapeTxt(line.Substring(eq + 1));
                    if (k.Length == 0 || v.Length == 0) continue;
                    _exactDict[k] = v;
                    string nk = NormalizeKey(k);
                    if (nk.Length > 0) _normDict[nk] = v;

                    if (k.Length <= 40 && v.Length <= 40)
                    {
                        string revK = v.Trim();
                        HashSet<string> enSet;
                        if (!_reverseZhToEn.TryGetValue(revK, out enSet))
                        {
                            enSet = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                            _reverseZhToEn[revK] = enSet;
                        }
                        enSet.Add(k.Trim());
                    }
                }
            }
        }

        public static string LookupZh(string raw)
        {
            if (string.IsNullOrEmpty(raw) || raw.Length <= 1) return raw;
            string val;
            if (_exactDict.TryGetValue(raw, out val)) return val;
            string nk = NormalizeKey(raw);
            if (_normDict.TryGetValue(nk, out val)) return val;
            return raw;
        }

#if MOD_TROLLBRIDGE
        private static void UnlockTmpInputField(TMP_InputField inp)
        {
            if (inp == null) return;
            UnityEngine.Input.imeCompositionMode = UnityEngine.IMECompositionMode.On;
            int id = inp.GetInstanceID();
            if (_unlockedInputIds.Contains(id)) return;
            _unlockedInputIds.Add(id);

            inp.characterValidation = TMP_InputField.CharacterValidation.None;
            inp.contentType = TMP_InputField.ContentType.Standard;
            inp.inputValidator = null;
            inp.onValidateInput = null;
            if (inp.characterLimit > 0 && inp.characterLimit < 50) inp.characterLimit = 0;

            if (inp.textComponent != null)
            {
                inp.textComponent.fontStyle = inp.textComponent.fontStyle & (~FontStyles.UpperCase);
                if (inp.textComponent.font != null) EnsureFontFallback(inp.textComponent.font);
            }
            TMP_Text ph = inp.placeholder as TMP_Text;
            if (ph != null)
            {
                ph.fontStyle = ph.fontStyle & (~FontStyles.UpperCase);
                if (ph.font != null) EnsureFontFallback(ph.font);
            }
        }

        private static void UnlockAllSceneInputFields()
        {
            TMP_InputField[] all = UnityEngine.Resources.FindObjectsOfTypeAll<TMP_InputField>();
            for (int i = 0; i < all.Length; i++) UnlockTmpInputField(all[i]);
        }

        private void LoadTrollBridgeTsv()
        {
            _tbVars["rat"] = "小老鼠";
            _tbVars["doggy"] = "富贵狗";
            _tbVars["dog"] = "狗狗";
            _tbVars["mole"] = "小鼹鼠";

            string tsv = Path.Combine(Paths.BepInExRootPath, @"Translation\zh\TrollBridge_Tables_zh.tsv");
            if (!File.Exists(tsv)) return;
            string[] lines = File.ReadAllLines(tsv, Encoding.UTF8);
            char[] seps = new char[] { ',', '，', ';', '；', '|' };
            for (int i = 0; i < lines.Length; i++)
            {
                string line = lines[i];
                if (string.IsNullOrEmpty(line) || line.StartsWith("#")) continue;
                string[] parts = line.Split('\t');
                if (parts.Length < 3) continue;
                string tbl = parts[0].Trim();
                string key = parts[1].Trim();
                string val = parts[2].Replace("\\n", "\n").Replace("\\r", "");
                if (string.Equals(tbl, "InputVocabulary", StringComparison.OrdinalIgnoreCase))
                {
                    string[] terms = val.Split(seps, StringSplitOptions.RemoveEmptyEntries);
                    List<string> list = new List<string>();
                    for (int t = 0; t < terms.Length; t++)
                    {
                        string tr = terms[t].Trim();
                        if (tr.Length > 0) list.Add(tr);
                    }
                    if (list.Count > 0) _tbVocab[key] = list;
                }
                else if (string.Equals(tbl, "VarGlossary", StringComparison.OrdinalIgnoreCase))
                {
                    _tbVars[key] = val;
                }
                else
                {
                    _tbText[tbl + "/" + key] = val;
                }
            }
        }

        private void PatchTrollBridge()
        {
            MethodInfo preGet = typeof(QuestQuestChinesePatch).GetMethod("TB_Get_Prefix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo preSmart = typeof(QuestQuestChinesePatch).GetMethod("TB_GetSmart_Prefix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo postTerms = typeof(QuestQuestChinesePatch).GetMethod("TB_GetTerms_Postfix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo preGsmUpd = typeof(QuestQuestChinesePatch).GetMethod("TB_GsmUpdate_Prefix", BindingFlags.NonPublic | BindingFlags.Static);

            Type lt = AccessTools.TypeByName("LocalizationText");
            if (lt != null)
            {
                MethodInfo mGet = AccessTools.Method(lt, "Get", new Type[] { typeof(string), typeof(string) });
                MethodInfo mSmart = AccessTools.Method(lt, "GetSmart", new Type[] { typeof(string), typeof(string), typeof(Dictionary<string, object>) });
                if (mGet != null) _harmony.Patch(mGet, new HarmonyMethod(preGet), null, null, null, null);
                if (mSmart != null) _harmony.Patch(mSmart, new HarmonyMethod(preSmart), null, null, null, null);
            }
            Type li = AccessTools.TypeByName("LocalizationInput");
            if (li != null)
            {
                MethodInfo mTerms = AccessTools.Method(li, "GetTerms", new Type[] { typeof(string) });
                if (mTerms != null) _harmony.Patch(mTerms, null, new HarmonyMethod(postTerms), null, null, null);
            }
            Type gsm = AccessTools.TypeByName("GameStateManager");
            if (gsm != null)
            {
                _gsmInputFieldInfo = AccessTools.Field(gsm, "inputField");
                MethodInfo mUpd = AccessTools.Method(gsm, "Update");
                if (mUpd != null && preGsmUpd != null)
                    _harmony.Patch(mUpd, new HarmonyMethod(preGsmUpd), null, null, null, null);
            }
        }

        private static bool TB_GsmUpdate_Prefix(object __instance)
        {
            try
            {
                if (__instance != null && _gsmInputFieldInfo != null)
                {
                    TMP_InputField inp = _gsmInputFieldInfo.GetValue(__instance) as TMP_InputField;
                    if (inp != null)
                    {
                        UnlockTmpInputField(inp);
                        if (inp.IsActive() && inp.interactable && !inp.isFocused)
                        {
                            inp.Select();
                            inp.ActivateInputField();
                        }
                    }
                    return false;
                }
            }
            catch { }
            return true;
        }

        private static bool TB_Get_Prefix(string table, string key, ref string __result)
        {
            string zh;
            if (_tbText.TryGetValue(table + "/" + key, out zh) && !string.IsNullOrEmpty(zh))
            {
                __result = zh;
                return false;
            }
            return true;
        }

        private static bool TB_GetSmart_Prefix(string table, string key, Dictionary<string, object> variables, ref string __result)
        {
            string zh;
            if (_tbText.TryGetValue(table + "/" + key, out zh) && !string.IsNullOrEmpty(zh))
            {
                if (variables != null)
                {
                    foreach (KeyValuePair<string, object> kv in variables)
                    {
                        string rep = kv.Value != null ? kv.Value.ToString() : "";
                        string mapped;
                        if (_tbVars.TryGetValue(rep, out mapped)) rep = mapped;
                        zh = zh.Replace("{" + kv.Key + "}", rep);
                    }
                }
                __result = zh;
                return false;
            }
            return true;
        }

        private static void TB_GetTerms_Postfix(string key, ref HashSet<string> __result)
        {
            List<string> extra;
            if (!string.IsNullOrEmpty(key) && _tbVocab.TryGetValue(key, out extra))
            {
                if (__result == null) __result = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                for (int i = 0; i < extra.Count; i++) __result.Add(extra[i]);
            }
        }
#endif

#if MOD_PIXELCRUSHERS
        private void PatchPixelCrushers()
        {
            MethodInfo preParse = typeof(QuestQuestChinesePatch).GetMethod("PC_Parse_Prefix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo postStr = typeof(QuestQuestChinesePatch).GetMethod("PC_Str_Postfix", BindingFlags.NonPublic | BindingFlags.Static);
            MethodInfo postIsChar = typeof(QuestQuestChinesePatch).GetMethod("PC_DropIsCharacter_Postfix", BindingFlags.NonPublic | BindingFlags.Static);

            Type ft = AccessTools.TypeByName("PixelCrushers.DialogueSystem.FormattedText");
            if (ft != null)
            {
                MethodInfo mp = AccessTools.Method(ft, "Parse");
                if (mp != null) _harmony.Patch(mp, new HarmonyMethod(preParse), null, null, null, null);
            }
            Type tt = AccessTools.TypeByName("PixelCrushers.TextTable");
            if (tt != null)
            {
                MethodInfo mf = AccessTools.Method(tt, "GetFieldText", new Type[] { typeof(string) });
                if (mf != null) _harmony.Patch(mf, null, new HarmonyMethod(postStr), null, null, null);
            }
            Type dm = AccessTools.TypeByName("PixelCrushers.DialogueSystem.DialogueManager");
            if (dm != null)
            {
                MethodInfo ml = AccessTools.Method(dm, "GetLocalizedText", new Type[] { typeof(string) });
                if (ml != null) _harmony.Patch(ml, null, new HarmonyMethod(postStr), null, null, null);
            }
            Type ci = AccessTools.TypeByName("PixelCrushers.DialogueSystem.CharacterInfo");
            if (ci != null)
            {
                MethodInfo mc = AccessTools.Method(ci, "GetLocalizedDisplayNameInDatabase", new Type[] { typeof(string) });
                if (mc != null) _harmony.Patch(mc, null, new HarmonyMethod(postStr), null, null, null);
            }
            Type dropUi = AccessTools.TypeByName("DropUI");
            Type dropSlot = AccessTools.TypeByName("DropSlot");
            if (dropUi != null && dropSlot != null)
            {
                _dropSlotNameField = AccessTools.Field(dropSlot, "slotCharacterName");
                MethodInfo mIsChar = AccessTools.Method(dropUi, "IsCharacter");
                if (mIsChar != null && postIsChar != null)
                    _harmony.Patch(mIsChar, null, new HarmonyMethod(postIsChar), null, null, null);
            }
        }

        private static void PC_Parse_Prefix(ref string rawText)
        {
            if (!string.IsNullOrEmpty(rawText)) rawText = LookupZh(rawText);
        }

        private static void PC_Str_Postfix(ref string __result)
        {
            if (!string.IsNullOrEmpty(__result)) __result = LookupZh(__result);
        }

        private static void PC_DropIsCharacter_Postfix(object __0, string __1, ref bool __result)
        {
            if (__result || __0 == null || string.IsNullOrEmpty(__1) || _dropSlotNameField == null) return;
            try
            {
                TMP_Text t = _dropSlotNameField.GetValue(__0) as TMP_Text;
                if (t == null || string.IsNullOrEmpty(t.text)) return;
                string shown = t.text.Trim();
                string actorZh = LookupZh(__1.Trim());
                if (string.Equals(shown, actorZh, StringComparison.OrdinalIgnoreCase))
                {
                    __result = true;
                    return;
                }
                HashSet<string> enSet;
                if (_reverseZhToEn.TryGetValue(shown, out enSet) && enSet.Contains(__1.Trim()))
                {
                    __result = true;
                }
            }
            catch { }
        }
#endif
    }
}