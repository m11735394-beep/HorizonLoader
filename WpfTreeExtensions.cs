using System;
using System.Collections.Generic;
using System.Windows;
using System.Windows.Documents;
using System.Windows.Media;
using System.Windows.Media.Media3D;

namespace HorizonLoader;

internal static class WpfTreeExtensions
{
    public static DependencyObject? GetSafeParent(this DependencyObject? current)
    {
        var candidate = current;
        var guard = 0;

        while (candidate is not null && guard++ < 64)
        {
            if (candidate is Visual or Visual3D)
            {
                try
                {
                    return VisualTreeHelper.GetParent(candidate);
                }
                catch (InvalidOperationException)
                {
                    return null;
                }
            }

            if (candidate is ContentElement contentElement)
            {
                DependencyObject? parent = null;
                try
                {
                    parent = ContentOperations.GetParent(contentElement);
                }
                catch (InvalidOperationException)
                {
                }

                if (parent is null && candidate is FrameworkContentElement frameworkContentElement)
                {
                    try
                    {
                        parent = frameworkContentElement.Parent;
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }

                if (parent is null)
                {
                    try
                    {
                        parent = LogicalTreeHelper.GetParent(candidate);
                    }
                    catch (InvalidOperationException)
                    {
                    }
                }

                candidate = parent;
                continue;
            }

            try
            {
                candidate = LogicalTreeHelper.GetParent(candidate);
            }
            catch (InvalidOperationException)
            {
                candidate = null;
            }
        }

        return null;
    }

    public static IEnumerable<DependencyObject> GetSafeVisualChildren(this DependencyObject? parent)
    {
        if (parent is not Visual and not Visual3D)
            yield break;

        int count;
        try
        {
            count = VisualTreeHelper.GetChildrenCount(parent);
        }
        catch (InvalidOperationException)
        {
            yield break;
        }

        for (var index = 0; index < count; index++)
        {
            DependencyObject? child;
            try
            {
                child = VisualTreeHelper.GetChild(parent, index);
            }
            catch (InvalidOperationException)
            {
                yield break;
            }

            if (child is not null)
                yield return child;
        }
    }
}
