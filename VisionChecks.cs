using System.Text.Json;

namespace BAAxis;

internal static class VisionChecks
{
    public static void Run(string directory)
    {
        using var json=JsonDocument.Parse(File.ReadAllText(Path.Combine(directory,"cases.json")));
        var templates=GuideVision.LoadTemplates();
        var results=new List<string>();int failed=0;
        foreach(var item in json.RootElement.EnumerateArray())
        {
            string name=item.GetProperty("name").GetString()!;
            int hand=item.GetProperty("hand").GetInt32(),slot=item.GetProperty("slot").GetInt32();
            int[] centers=hand==5?[1197,1317,1437,1557,1677]:[1347,1497,1647];
            var rect=new Rectangle(centers[slot]-35,hand==5?925:885,70,65);
            var images=item.GetProperty("files").EnumerateArray().Select(x=>new Bitmap(Path.Combine(directory,x.GetString()!))).ToArray();
            try
            {
                var before=GuideVision.ReadCard(images[0],rect);
                bool selecting=GuideVision.HasSelectionBanner(images[1]);
                var kind=GuideVision.Classify(images[1],templates);
                var detector=new GuideCastDetector();detector.Select(slot,before,0);
                var cards=Enumerable.Repeat(before,hand).ToArray();
                detector.Observe(cards,selecting,kind,100);
                int found=0;
                GuideCastKind? confirmedKind=null;
                bool released=false,seen=selecting;
                // These video fixtures have no input log. Anchor the release attempt at
                // the selection-banner transition; this tests image evidence, not hooks.
                var sequence=Directory.GetFiles(directory,name+"-seq-*.jpg").Order().ToArray();
                for(int i=0;i<sequence.Length;i++)
                {
                    using var frame=new Bitmap(sequence[i]);
                    bool banner=GuideVision.HasSelectionBanner(frame);
                    long now=150+i*50;
                    if(seen && !banner && !released){detector.Release(now);released=true;}
                    seen|=banner;
                    cards[slot]=GuideVision.ReadCard(frame,rect);
                    var currentKind=GuideVision.Classify(frame,templates);
                    using(var header=frame.Clone(new Rectangle(0,0,300,150),frame.PixelFormat))
                        if(GuideVision.Classify(header,templates)!=currentKind) failed++;
                    using(var handRegion=frame.Clone(new Rectangle(1160,875,560,120),frame.PixelFormat))
                        if(GuideVision.ReadCard(handRegion,new Rectangle(rect.X-1160,rect.Y-875,rect.Width,rect.Height))!=cards[slot]) failed++;
                    if(detector.Observe(cards,banner,currentKind,now) is GuideCast cast){found++;confirmedKind=cast.Kind;}
                }
                int expected=item.GetProperty("expected").GetInt32();
                string expectedKind=name switch {"hina-open"=>"HinaOpen","hina-shot"=>"HinaShot","rio-copy"=>"Copy",_=>item.GetProperty("kind").GetString()!};
                bool correct=found==expected && (expected==0 || confirmedKind.ToString()==expectedKind);
                if(!correct) failed++;
                results.Add($"{(correct?"PASS":"FAIL")} {name}: events {found}/{expected}; selected {selecting}; kind {kind}; frames {sequence.Length}");
            }
            finally{foreach(var image in images) image.Dispose();}
        }
        // A release attempt without observed selection never succeeds, even with gray cards.
        var empty=new GuideCastDetector();empty.Select(0,new(.5,.5),0);empty.Release(100);
        if(empty.Observe([new(0,.4)],false,GuideCastKind.Unknown,200)!=null) failed++;
        // Reset cancels pending work and prevents delayed completion after manual correction.
        empty.Reset();if(empty.Observe([new(0,.4)],false,GuideCastKind.Unknown,300)!=null) failed++;
        var earlyRelease=new GuideCastDetector();
        earlyRelease.Select(0,new(.5,.5),0);earlyRelease.Release(5);
        earlyRelease.Observe([new(.5,.5)],true,GuideCastKind.Fire,10);
        earlyRelease.Observe([new(.02,.4)],false,GuideCastKind.Unknown,30);
        if(earlyRelease.Observe([new(.02,.4)],false,GuideCastKind.Unknown,50)?.Kind!=GuideCastKind.Fire) failed++;
        // Selection alone and a click with unchanged cards are insufficient.
        var click=new GuideCastDetector();click.Select(0,new(.5,.5),0);
        click.Observe([new(.5,.5)],true,GuideCastKind.Unknown,50);click.Release(100);
        for(int i=0;i<10;i++) if(click.Observe([new(.5,.5)],false,GuideCastKind.Unknown,150+i*50)!=null) failed++;
        // Zero-cost skills and discounted skills use exactly the same visual evidence.
        click.Reset();click.Select(0,new(.5,.5),0);
        click.Observe([new(.5,.5)],true,GuideCastKind.Unknown,50);click.Release(100);
        if(click.Observe([new(.02,.5)],false,GuideCastKind.Unknown,150)!=null) failed++;
        if(click.Observe([new(.02,.5)],false,GuideCastKind.Unknown,200)==null) failed++;
        if(click.Observe([new(.02,.5)],false,GuideCastKind.Unknown,250)!=null) failed++;
        var fast=new GuideCastDetector();
        fast.Select(0,new(.5,.5),0);fast.Observe([new(.5,.5),new(.5,.5)],true,GuideCastKind.HinaShot,10);fast.Release(20);
        int generation=fast.Generation;
        fast.Select(1,new(.5,.5),30);
        fast.Observe([new(.02,.5),new(.5,.5)],true,GuideCastKind.Charge,40);
        var first=fast.Observe([new(.02,.5),new(.5,.5)],true,GuideCastKind.Charge,60);
        if(first?.Slot!=0 || first.Generation!=generation || first.Kind!=GuideCastKind.HinaShot) failed++;
        fast.Release(70);
        fast.Observe([new(.02,.5),new(.02,.5)],false,GuideCastKind.Unknown,80);
        if(fast.Observe([new(.02,.5),new(.02,.5)],false,GuideCastKind.Unknown,100)?.Slot!=1) failed++;
        var special=new AutoGuideSession("礼奈*1\n机甲爱*1\n莉音复制 A");
        if(special.Accepts(GuideCastKind.Charge) || !special.Accepts(GuideCastKind.HinaOpen)) failed++;
        special.Confirm(0,2);
        if(!special.Accepts(GuideCastKind.HinaShot,2) || special.Accepts(GuideCastKind.HinaShot,1) || special.Accepts(GuideCastKind.HinaOpen)) failed++;
        special.Confirm(10);special.Confirm(20);
        if(!special.Accepts(GuideCastKind.Copy)) failed++;
        results.Add($"State checks: {(failed==0?"PASS":"FAIL")}; no selection, cancellation, reset, two-frame confirmation, single emission; no cost input.");
        results.Add(GuideStressChecks.Run());
        File.WriteAllLines(Path.Combine(directory,"vision-check-results.txt"),results);
        foreach(string result in results) Console.WriteLine(result);
        if(failed>0) throw new Exception($"Vision checks failed: {failed}");
    }
}
