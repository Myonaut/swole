using System;
using System.Collections;
using System.Collections.Generic;

using Swole.Script;

namespace Swole
{

    [Serializable]
    public class ContentPackage : IEnumerable<IContent>
    {

        private List<IContent> orphanedContent;
        private static readonly List<IContent> disposeSelfOnly = new List<IContent>();
        private static bool TryUnorphanContent(IContent content, IContent validContent)
        {
            if (ReferenceEquals(content, validContent)) return true;

            if (validContent.IsIdenticalAsset(content))
            {
                disposeSelfOnly.Add(content); 
                return true;
            }

            return false;
        }
        public void DisposeOrphanedContent()
        {
            if (orphanedContent != null) 
            {
                if (content != null)
                {
                    disposeSelfOnly.Clear();
                    for (int a = 0; a < content.Length; a++)
                    {
                        var c = content[a];
                        if (c == null) continue;

                        orphanedContent.RemoveAll(i => TryUnorphanContent(i, c));  
                    }
                    foreach (var selfOrphan in disposeSelfOnly)
                    {
                        try
                        {
                            selfOrphan.DisposeSelf();
                        }
                        catch (Exception ex)
                        {
                            swole.LogError(ex);
                        }
                    }
                    disposeSelfOnly.Clear();
                }
                for (int a = 0; a < orphanedContent.Count; a++)
                {
                    var orphan = orphanedContent[a];
                    if (orphan == null) continue;

                    try
                    {
                        orphan.Dispose();
                    }
                    catch (Exception ex)
                    {
                        swole.LogError(ex);
                    }
                }
                orphanedContent.Clear();
                orphanedContent = null;
            } 
        }

        public void DisposeContent()
        {
            if (content != null)
            {
                foreach (var c in content) if (c != null) 
                    {
                        try
                        {
                            c.Dispose();
                        }
                        catch (Exception ex)
                        {
                            swole.LogError(ex);
                        }
                    }
            }

            content = null;
            lazyEntries = null;

            DisposeOrphanedContent();
        }

        /// <summary>
        /// A file in the package whose content has not been loaded yet.
        /// </summary>
        public class LazyContentEntry
        {
            public string name;
            public string path;
            public Type contentType;
            public Func<IContent> loader;
        }

        [NonSerialized]
        private List<LazyContentEntry> lazyEntries;

        public int UnloadedContentCount => lazyEntries == null ? 0 : lazyEntries.Count;
        public bool HasUnloadedContent => UnloadedContentCount > 0;
        public LazyContentEntry GetUnloadedContentEntry(int index) => index < 0 || index >= UnloadedContentCount ? null : lazyEntries[index];

        /// <summary>
        /// Registers a file whose content will only be loaded when it is requested.
        /// </summary>
        public void AddLazyContent(string name, string path, Type contentType, Func<IContent> loader)
        {
            if (loader == null || contentType == null) return;
            if (lazyEntries == null) lazyEntries = new List<LazyContentEntry>();
            lazyEntries.Add(new LazyContentEntry() { name = name, path = path, contentType = contentType, loader = loader });
        }

        private bool LoadLazyEntry(int index)
        {
            if (lazyEntries == null || index < 0 || index >= lazyEntries.Count) return false;

            var entry = lazyEntries[index];
            lazyEntries.RemoveAt(index);
            if (lazyEntries.Count <= 0) lazyEntries = null;

            IContent loaded = null;
            try
            {
                loaded = entry.loader();
            }
            catch (Exception ex)
            {
                swole.LogError($"Encountered an error while loading content from '{entry.path}' in package '{GetIdentityString()}'");
                swole.LogError(ex);
            }
            if (loaded == null) return false;

            if (content == null)
            {
                content = new IContent[] { loaded };
            }
            else
            {
                Array.Resize(ref content, content.Length + 1);
                content[content.Length - 1] = loaded;
            }

            return true;
        }

        private static bool LazyTypeMatches(Type entryType, Type requestedType) => requestedType == null || requestedType.IsAssignableFrom(entryType) || entryType.IsAssignableFrom(requestedType);

        /// <summary>
        /// Loads all content that has not been loaded yet.
        /// </summary>
        public void EnsureFullyLoaded()
        {
            while (lazyEntries != null && lazyEntries.Count > 0) LoadLazyEntry(0);
        }

        /// <summary>
        /// Loads all unloaded content that could be of the given type.
        /// </summary>
        public void EnsureLoaded(Type contentType)
        {
            if (lazyEntries == null) return;
            for (int a = lazyEntries.Count - 1; a >= 0; a--)
            {
                if (lazyEntries == null) break;
                if (a >= lazyEntries.Count) continue;
                if (LazyTypeMatches(lazyEntries[a].contentType, contentType)) LoadLazyEntry(a);
            }
        }

        private bool TryLoadLazyContent(string contentName, Type contentType, bool caseSensitive)
        {
            if (lazyEntries == null) return false;

            for (int a = 0; a < lazyEntries.Count; a++)
            {
                var entry = lazyEntries[a];
                if (!LazyTypeMatches(entry.contentType, contentType)) continue;
                string ename = entry.name;
                if (!caseSensitive && !string.IsNullOrWhiteSpace(ename)) ename = ename.ToLower();
                if (ename == contentName) return LoadLazyEntry(a);
            }

            return false;
        }

        private SourcePackage cachedSourcePackage;
        public SourcePackage CachedSourcePackage => cachedSourcePackage;

        private static readonly List<SourceScript> _tempScripts = new List<SourceScript>(); 
        /// <summary>
        /// Returns a SourcePackage containing all of the scripts in the ContentPackage.
        /// </summary>
        public SourcePackage AsSourcePackage()
        {

            if (cachedSourcePackage != null) return cachedSourcePackage; 

            _tempScripts.Clear();

            EnsureLoaded(typeof(SourceScript));
            if (content != null)
            {

                for (int a = 0; a < content.Length; a++) if (content[a] is SourceScript script) _tempScripts.Add(script);

            }

            cachedSourcePackage = new SourcePackage(manifest, _tempScripts, false);
            _tempScripts.Clear();

            return cachedSourcePackage;

        }
        public SourcePackage SourcePackage => AsSourcePackage();

        public ContentPackage(PackageManifest manifest)
        {
            this.manifest = manifest;   
        }
        public ContentPackage(List<IContent> orphanedContent, PackageManifest manifest)
        {
            this.orphanedContent = orphanedContent; 
            this.manifest = manifest;
        }

        private static readonly List<PackageIdentifier> depsViewer = new List<PackageIdentifier>();
        public ContentPackage(PackageManifest manifest, IContent content, bool ensureDependencies = true, List<IContent> orphanedContent = null)
        {
            this.orphanedContent = orphanedContent;
            this.content = new IContent[] { content };

            if (ensureDependencies)
            {

                depsViewer.Clear();
                content.ExtractPackageDependencies(depsViewer);
                bool replace = false;

                int cA = depsViewer.Count;
                for (int a = 0; a < manifest.DependencyCount; a++) depsViewer.Add(manifest.GetDependency(a));
                int cB = depsViewer.Count;
                for (int a = 0; a < cA; a++)
                {
                    var dep = depsViewer[a];
                    bool present = false;
                    for (int b = cA; b < cB; b++)
                    {
                        if (depsViewer[b].Equals(dep))
                        {
                            present = true;
                            break;
                        }
                    }
                    if (!present)
                    {
                        replace = true;
                        depsViewer.Add(dep);
                    }
                }

                if (replace) // Only allocate new array if necessary
                {
                    depsViewer.RemoveRange(0, cA);
                    manifest.dependencies = depsViewer.ToArray();
                }

            }

            this.manifest = manifest;

        }
         
        public ContentPackage(PackageManifest manifest, ICollection<IContent> content, bool ensureDependencies = true, List<IContent> orphanedContent = null)
        {
            this.orphanedContent = orphanedContent;
            if (content != null)
            {

                this.content = new IContent[content.Count];
                int i = 0;
                foreach (var c in content)
                {
                    this.content[i] = c;
                    i++;
                }

                if (ensureDependencies)
                {

                    depsViewer.Clear();
                    bool replace = false;

                    for (int a = 0; a < manifest.DependencyCount; a++) depsViewer.Add(manifest.GetDependency(a));

                    for (int s = 0; s < this.content.Length; s++)
                    {
                        var cont = this.content[s];

                        int cA = depsViewer.Count;
                        cont.ExtractPackageDependencies(depsViewer);
                        int cB = depsViewer.Count;

                        for (int a = cA; a < cB; a++)
                        {
                            var dep = depsViewer[a];
                            bool present = false;
                            for (int b = 0; b < cA; b++)
                            {
                                if (depsViewer[b].Equals(dep))
                                {
                                    present = true;
                                    break;
                                }
                            }
                            if (!present)
                            {
                                replace = true;
                                depsViewer.Add(dep);
                            }
                        }
                    }

                    if (replace) // Only allocate new array if necessary
                    {
                        manifest.dependencies = depsViewer.ToArray();
                    }

                }

            }
            else this.content = null;

            this.manifest = manifest;

        }

        protected readonly PackageManifest manifest;
        public PackageManifest Manifest => manifest;

        public bool HasURL => Manifest.HasURL;
        public bool NameIsValid => Manifest.NameIsValid;
        public bool VersionIsValid => Manifest.VersionIsValid;

        /// <summary>
        /// Optional origin url
        /// </summary>
        public string URL => Manifest.URL;
        public string Name => Manifest.Name;
        public Version Version => Manifest.Version;
        public string VersionString => Manifest.VersionString;
        public string GetIdentityString() => Manifest.GetIdentityString();
        public PackageIdentifier GetIdentity() => Manifest.GetIdentity();
        public override string ToString() => GetIdentityString();

        public string Curator => Manifest.Curator;
        public string Description => Manifest.Description;
        public string[] Tags => Manifest.Tags;

        [NonSerialized]
        protected IContent[] content;

        public List<IContent> AsList(List<IContent> list = null)
        {
            if (list == null) list = new List<IContent>();
            CopyIntoList(list);
            return list;
        }
        public void CopyIntoList(IList<IContent> list)
        {
            if (list == null) return;
            for (int a = 0; a < ContentCount; a++) if (content[a] != null) list.Add(content[a]);
        }

        /// <summary>
        /// Total content count. Forces any unloaded content to load, since callers expect to be able to access all of it.
        /// </summary>
        public int ContentCount
        {
            get
            {
                EnsureFullyLoaded();
                return LoadedContentCount;
            }
        }
        /// <summary>
        /// Number of content objects currently loaded, without loading anything.
        /// </summary>
        public int LoadedContentCount => content == null ? 0 : content.Length;
        public IContent GetContent(int index) => index < 0 || index >= ContentCount ? default : content[index];
        public IContent this[int index] => GetContent(index);
        private int IndexOfLoaded(string contentName, Type contentType, bool caseSensitive)
        {
            for (int a = 0; a < LoadedContentCount; a++)
            {
                var c = content[a];
                if (c == null || !contentType.IsAssignableFrom(c.GetType())) continue;
                string cname = c.Name;
                if (!caseSensitive && !string.IsNullOrWhiteSpace(cname)) cname = cname.ToLower(); 
                if (cname == contentName) return a;
            }
            return -1;
        }
        public int IndexOf(string contentName, Type contentType, bool caseSensitive = false)
        {
            if (string.IsNullOrEmpty(contentName) || contentType == null) return -1;
            if (!caseSensitive) contentName = contentName.ToLower();

            int index = IndexOfLoaded(contentName, contentType, caseSensitive);
            if (index >= 0 || !HasUnloadedContent) return index;

            // Try to load only the file with the matching name
            if (TryLoadLazyContent(contentName, contentType, caseSensitive))
            {
                index = IndexOfLoaded(contentName, contentType, caseSensitive);
                if (index >= 0) return index;
            }

            // File name may not match the content name, so load all unloaded content of a matching type
            EnsureLoaded(contentType);
            return IndexOfLoaded(contentName, contentType, caseSensitive);
        }
        public bool Contains(string contentName, Type contentType, bool caseSensitive = false) => IndexOf(contentName, contentType, caseSensitive) >= 0;
        public bool TryFind<T>(out T contentObj, string contentName, bool caseSensitive = false) where T : IContent
        {
            contentObj = default;
            if (TryFind(out var content, contentName, typeof(T), caseSensitive))
            {
                if (content is T)
                {
                    contentObj = (T)content;  
                    return true;
                }
            }

            return false;
        }
        public bool TryFind(out IContent contentObj, string contentName, System.Type type, bool caseSensitive = false)
        {
            contentObj = null;
            if (!typeof(IContent).IsAssignableFrom(type)) return false; 

            contentObj = default;
            int ind = IndexOf(contentName, type, caseSensitive);
            if (ind >= 0)
            {
                contentObj = content[ind];
                return true;
            }

            return false;
        }

        public bool TryFindLoader<T>(out ContentLoader<T> contentLoader, string contentName, bool caseSensitive = false) where T : IContent
        {
            contentLoader = null;
            if (TryFind<T>(out var content, contentName, caseSensitive)) // TODO: Temporary
            {
                contentLoader = new ContentLoader<T>(content);
                return true;
            }
            return false;
        }

        public int DependencyCount => Manifest.DependencyCount;
        public PackageIdentifier GetDependency(int index) => Manifest.GetDependency(index);
        public string GetDependencyString(int index) => Manifest.GetDependencyString(index);

        public ContentPackageEnumerator GetEnumerator() => new ContentPackageEnumerator(this);
        IEnumerator<IContent> IEnumerable<IContent>.GetEnumerator() => GetEnumerator();
        IEnumerator IEnumerable.GetEnumerator() => GetEnumerator();

        public IEnumerable<T> FindAll<T>() where T : IContent
        {
            EnsureLoaded(typeof(T));
            if (content == null) yield break;

            for(int i = 0; i < content.Length; i++)
            {
                var c = content[i];
                if (c is T ct) yield return ct;
            }
        }

    }

    public class ContentPackageEnumerator : IEnumerator<IContent>
    {
        protected ContentPackage package;

        // Enumerators are positioned before the first element
        // until the first MoveNext() call.
        int position = -1;

        public ContentPackageEnumerator(ContentPackage package)
        {
            this.package = package;
        }

        public bool MoveNext()
        {
            if (package == null) throw new ObjectDisposedException(nameof(ContentPackageEnumerator));
            position++;
            return (position < package.ContentCount);
        }

        public void Reset()
        {
            if (package == null) throw new ObjectDisposedException(nameof(ContentPackageEnumerator));
            position = -1;
        }

        public void Dispose()
        {
            this.package = null;
        }

        object IEnumerator.Current
        {
            get
            {
                return Current;
            }
        }

        public IContent Current
        {
            get
            {
                if (package == null) throw new ObjectDisposedException(nameof(ContentPackageEnumerator));
                try
                {
                    return package[position];
                }
                catch (IndexOutOfRangeException)
                {
                    throw new InvalidOperationException();
                }
            }
        }
    }

}
