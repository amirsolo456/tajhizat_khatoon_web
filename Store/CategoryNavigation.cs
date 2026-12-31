namespace Store;

/// <summary>Presentation only; group rows remain direct links to their existing category routes.</summary>
public sealed record CategoryNavigationEntry(Category Category,int Depth,bool IsGroup);

public static class CategoryNavigation
{
    // Only the active storefront snapshot is provided. Broken or unavailable parent
    // references promote their active children to roots, never hide reachable routes.
    // An iterative walk with visited slugs also handles legacy cycles and deep hierarchies.
    public static IReadOnlyList<CategoryNavigationEntry> Build(IReadOnlyList<Category> active)
    {
        var ordered=active.OrderBy(x=>x.SortOrder).ThenBy(x=>x.Id).ToArray();
        var ids=ordered.Where(x=>x.Id.HasValue).Select(x=>x.Id!.Value).ToHashSet();
        bool HasParent(Category c)=>c.ParentId is long parent&&parent!=c.Id&&ids.Contains(parent);
        var children=ordered.Where(HasParent).GroupBy(x=>x.ParentId!.Value)
            .ToDictionary(g=>g.Key,g=>g.ToArray());
        var result=new List<CategoryNavigationEntry>(ordered.Length);
        var visited=new HashSet<string>(StringComparer.Ordinal);
        void Walk(Category root)
        {
            var pending=new Stack<(Category Node,int Depth)>();
            pending.Push((root,0));
            while(pending.TryPop(out var item))
            {
                if(!visited.Add(item.Node.Slug))continue;
                var descendants=item.Node.Id is long id&&children.TryGetValue(id,out var rows)
                    ?rows.Where(c=>!visited.Contains(c.Slug)).ToArray():Array.Empty<Category>();
                result.Add(new(item.Node,item.Depth,descendants.Length>0));
                for(var i=descendants.Length-1;i>=0;i--)
                    pending.Push((descendants[i],item.Depth+1));
            }
        }
        foreach(var root in ordered.Where(x=>!HasParent(x)))Walk(root);
        // A cyclic component has no root. Expose all remaining links exactly once.
        foreach(var remaining in ordered)Walk(remaining);
        return result;
    }
}
