namespace BAAxis;

internal static class GuideStressChecks
{
    public static string RepeatedPauses()
    {
        var random=new Random(98217);
        int cycles=0;
        foreach(int handSize in new[]{3,5})
        for(int test=0;test<1000;test++)
        {
            var detector=new GuideCastDetector();
            var ready=Enumerable.Repeat(new CardAppearance(.5,.6),handSize).ToArray();
            var gray=Enumerable.Repeat(new CardAppearance(.02,.4),handSize).ToArray();
            long now=0;
            int slot=test%handSize;
            detector.Select(slot,ready[slot],now++);
            detector.Observe(ready,true,GuideCastKind.Fire,now++);
            int pauses=random.Next(1,51);
            for(int pause=0;pause<pauses;pause++)
            {
                if(detector.Observe(gray,false,GuideCastKind.Unknown,now++,true)!=null) throw new Exception("暂停画面错误翻行");
                now+=random.Next(1,60000);
                if(detector.Observe(gray,false,GuideCastKind.Unknown,now++,true)!=null) throw new Exception("暂停保持错误翻行");
                if(detector.Observe(ready,true,GuideCastKind.Fire,now++)!=null) throw new Exception("仅选中时错误翻行");
                cycles++;
            }
            detector.Release(now++);
            now+=random.Next(1,1000);
            detector.Observe(gray,false,GuideCastKind.Unknown,now++);
            if(detector.Observe(gray,false,GuideCastKind.Unknown,now++)?.Slot!=slot) throw new Exception("反复暂停后漏记释放");
            // Next EX uses either the original slot or slot 2/3 immediately.
            int next=test%3==0?slot:1+test%2;
            detector.Select(next,ready[next],now++);
            detector.Observe(ready,true,GuideCastKind.Charge,now++);
            detector.Release(now++);
            detector.Observe(gray,false,GuideCastKind.Unknown,now++);
            if(detector.Observe(gray,false,GuideCastKind.Unknown,now++)?.Slot!=next) throw new Exception("恢复后2/3或原牌位漏记");
            if(detector.Observe(gray,false,GuideCastKind.Unknown,now++)!=null) throw new Exception("重复释放计数");
        }
        return $"PASS 2000 repeated-pause scenarios / {cycles} pause-resume cycles; original slot and slots 2/3; 1-1000ms observation gaps; 0 missing/duplicate/out-of-order confirmations.";
    }
    public static string Run()
    {
        static void Check(bool condition,string scenario)
        {
            if(!condition) throw new Exception("极端时序检查失败："+scenario);
        }
        var random=new Random(64031);
        for(int iteration=0;iteration<3000;iteration++)
        {
            int count=iteration%2==0?3:5;
            int slot=random.Next(count);
            var ready=Enumerable.Repeat(new CardAppearance(.5,.6),count).ToArray();
            var gray=(CardAppearance[])ready.Clone();gray[slot]=new(.02,.4);
            var detector=new GuideCastDetector();
            detector.Select(slot,ready[slot],0);
            // Release can precede the first sampled selection frame.
            detector.Release(1);
            detector.Observe(ready,true,GuideCastKind.Fire,2);
            detector.Observe(gray,false,GuideCastKind.Unknown,3);
            int duration=random.Next(1,3600000);
            Check(detector.Observe(gray,false,GuideCastKind.Unknown,4,true)==null,"暂停时不翻行");
            Check(detector.Observe(gray,false,GuideCastKind.Unknown,4+duration,true)==null,"长暂停冻结识别时间");
            var cast=detector.Observe(gray,false,GuideCastKind.Unknown,5+duration);
            Check(cast?.Slot==slot && cast.Kind==GuideCastKind.Fire && cast.At==5+duration,"暂停后恢复上一张牌且保留真实时间");
            Check(detector.Observe(gray,false,GuideCastKind.Unknown,6+duration)==null,"恢复后不重复计数");
            // Repeat the same slot after it becomes ready, or switch to another.
            int next=iteration%3==0?slot:random.Next(count);
            detector.Select(next,ready[next],7+duration);
            detector.Observe(ready,true,GuideCastKind.Charge,8+duration);
            detector.Release(9+duration);
            var nextGray=(CardAppearance[])ready.Clone();nextGray[next]=new(.02,.4);
            detector.Observe(nextGray,false,GuideCastKind.Unknown,10+duration);
            Check(detector.Observe(nextGray,false,GuideCastKind.Unknown,11+duration)?.Slot==next,"解除暂停后换位或原位释放");
            detector.Select(next,ready[next],12+duration);
            detector.Observe(ready,true,GuideCastKind.Unknown,13+duration);
            detector.Release(14+duration);detector.CancelSelection();
            Check(detector.Observe(nextGray,false,GuideCastKind.Unknown,15+duration)==null,"取消后不翻行");
            detector.Reset();
            Check(detector.Observe(nextGray,false,GuideCastKind.Unknown,16+duration)==null,"重开后无残留");
        }
        // Multiple confirmed releases await UI delivery in their original order.
        var chain=new GuideCastDetector();
        CardAppearance[] cards=[new(.5,.6),new(.5,.6),new(.5,.6)];
        for(int slot=0;slot<3;slot++)
        {
            chain.Select(slot,new(.5,.6),slot*10);
            chain.Observe(cards,true,GuideCastKind.Unknown,slot*10+1);
            chain.Release(slot*10+2);
        }
        CardAppearance[] allGray=[new(.02,.4),new(.02,.4),new(.02,.4)];
        chain.Observe(allGray,false,GuideCastKind.Unknown,40);
        for(int slot=0;slot<3;slot++) Check(chain.Observe(allGray,false,GuideCastKind.Unknown,41+slot)?.Slot==slot,"1/2/3 连续操作顺序");
        Check(chain.Observe(allGray,false,GuideCastKind.Unknown,50)==null,"连放无额外翻行");
        var replaced=new GuideCastDetector();
        replaced.Select(0,new(.5,.6),0);replaced.Observe(cards,true,GuideCastKind.Unknown,1);replaced.Release(2);
        replaced.Select(0,new(.5,.6),3);replaced.Observe(cards,true,GuideCastKind.Unknown,4);replaced.Release(5);
        replaced.Observe(allGray,false,GuideCastKind.Unknown,6);
        Check(replaced.Observe(allGray,false,GuideCastKind.Unknown,7)!=null,"原位重新选牌");
        Check(replaced.Observe(allGray,false,GuideCastKind.Unknown,8)==null,"一次灰态不算两次释放");
        var unseen=new GuideCastDetector();
        unseen.Select(0,new(.5,.6),0);unseen.Release(1);
        for(int i=0;i<20;i++) Check(unseen.Observe(allGray,false,GuideCastKind.Unknown,2+i*17)==null,"缺失选牌证据时不凭点击猜测成功");
        var held=new GuideCastDetector();
        held.Select(0,new(.5,.6),0);held.Observe(cards,true,GuideCastKind.Copy,1);
        held.Observe(allGray,false,GuideCastKind.Unknown,2,true);
        held.Observe(allGray,false,GuideCastKind.Unknown,900002,true);
        held.Observe(cards,true,GuideCastKind.Copy,900003);
        held.Release(900004);
        held.Observe(allGray,false,GuideCastKind.Unknown,900005);
        Check(held.Observe(allGray,false,GuideCastKind.Unknown,900006)?.Kind==GuideCastKind.Copy,"暂停选中状态恢复后再释放");
        return "PASS 3000 randomized 3/5-card sequences: early release, long pause, same-slot reuse, slot switching, cancellation, restart, ordered 1/2/3 releases and duplicate suppression.";
    }
}
