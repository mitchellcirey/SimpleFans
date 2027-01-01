using System.Diagnostics;
using System.IO;
using System.Windows;
using System.Windows.Controls;

namespace SimpleFans;

internal sealed record NoteSection(string Title,List<string> Changes);

internal sealed record PatchNotes(Version Version,List<NoteSection> Sections)
{
    // The same small Markdown files are used for the offline page and GitHub.
    // Render plain text only. No web view or remote release body is involved.
    private const string Prefix="SimpleFans.Notes.";
    internal static PatchNotes[] Load()
    {
        var assembly=typeof(PatchNotes).Assembly;
        var releases=new List<PatchNotes>();
        foreach(string resource in assembly.GetManifestResourceNames().Where(n=>n.StartsWith(Prefix,StringComparison.Ordinal)))
        {
            if(!Version.TryParse(resource[Prefix.Length..],out var version) || version.Build<0 || version.Revision>=0)
                throw new InvalidDataException("Invalid patch note version in "+resource);
            using var stream=assembly.GetManifestResourceStream(resource) ?? throw new InvalidDataException(resource);
            using var reader=new StreamReader(stream);
            var sections=new List<NoteSection>();
            while(reader.ReadLine() is string line)
            {
                if(string.IsNullOrWhiteSpace(line)) continue;
                if(line.StartsWith("## ",StringComparison.Ordinal) && line[3..].Trim().Length>0)
                    sections.Add(new(line[3..].Trim(),[]));
                else if(line.StartsWith("- ",StringComparison.Ordinal) && sections.Count>0 && line[2..].Trim().Length>0)
                    sections[^1].Changes.Add(line[2..].Trim());
                else throw new InvalidDataException("Expected a heading or a bullet in "+resource);
            }
            if(sections.Count==0 || sections.Any(s=>s.Changes.Count==0))
                throw new InvalidDataException("Missing changes in "+resource);
            releases.Add(new(version,sections));
        }
        var sorted=releases.OrderByDescending(r=>r.Version).ToArray();
        if(sorted.Length==0 || sorted[0].Version!=ReleaseClient.Current)
            throw new InvalidDataException("Patch notes do not match this version of Simple Fans.");
        return sorted;
    }
}

public partial class MainWindow
{
    private void OpenPatchNotes()
    {
        if(NoteVersions.Children.Count==0)
        {
            try
            {
                foreach(var release in PatchNotes.Load())
                {
                    var button=new RadioButton { Content=release.Version.ToString(),MinWidth=60 };
                    button.SetResourceReference(StyleProperty,"Segment");
                    button.Checked+=(_,_)=>{
                        NoteSections.ItemsSource=release.Sections;
                        Scroll.ScrollToTop();
                    };
                    NoteVersions.Children.Add(button);
                }
            }
            catch(Exception ex) when(ex is IOException or InvalidDataException)
            {
                Trace.TraceError("Cannot open patch notes. "+ex.Message);
                NotesError.Visibility=Visibility.Visible;
                return;
            }
        }
        ((RadioButton)NoteVersions.Children[0]).IsChecked=true;
    }
}
