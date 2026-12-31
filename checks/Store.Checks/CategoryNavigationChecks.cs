using Store;

internal static class CategoryNavigationChecks
{
    private static Category C(long id,string slug,int order,long? parent=null)=>new(slug,slug)
        {Id=id,SortOrder=order,ParentId=parent};
    private static void Check(bool value,string label)
    {
        if(!value)throw new InvalidOperationException(label);
        Console.WriteLine("PASS: "+label);
    }
    public static void Run()
    {
        var flat=CategoryNavigation.Build([C(2,"second",2),C(1,"first",1)]);
        Check(flat.Select(e=>e.Category.Slug).SequenceEqual(["first","second"])
            &&flat.All(e=>e.Depth==0&&!e.IsGroup),"category menu flat categories preserve admin sort without fictional groups");
        var hierarchy=CategoryNavigation.Build([
            C(1,"parent",3),C(2,"child-late",8,1),C(3,"child-first",2,1),
            C(4,"nested",5,3),C(5,"standalone",1),C(6,"orphan",4,999)]);
        Check(hierarchy.Select(e=>e.Category.Slug).SequenceEqual(["standalone","parent","child-first","nested","child-late","orphan"]),
            "category menu parent follows sibling sort and promotes active orphan");
        Check(hierarchy.Select(e=>(e.Depth,e.IsGroup)).SequenceEqual([(0,false),(0,true),(1,true),(2,false),(1,false),(0,false)]),
            "category menu nested grouping retains parent and all child links");
        var cyclic=CategoryNavigation.Build([C(10,"cycle-a",0,11),C(11,"cycle-b",1,10),C(12,"self",2,12)]);
        Check(cyclic.Count==3&&cyclic.Select(e=>e.Category.Slug).Distinct().Count()==3,
            "category menu legacy cycles and self-parent terminate without duplicate links");
        var deep=CategoryNavigation.Build(Enumerable.Range(1,2000)
            .Select(i=>C(i,"node-"+i,i,i==1?null:i-1)).ToArray());
        Check(deep.Count==2000&&deep[^1].Depth==1999,"category menu deep hierarchy uses non-recursive walk");
        Check(CategoryNavigation.Build([]).Count==0,"category menu supports an empty active catalog");
    }
}
