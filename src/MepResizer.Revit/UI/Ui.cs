using System.Collections.Generic;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;

namespace MepResizer.Revit.UI
{
    /// <summary>Small helpers for building the dialogs in code.</summary>
    internal static class Ui
    {
        public static TextBlock Heading(string text)
        {
            return new TextBlock
            {
                Text = text,
                FontWeight = FontWeights.SemiBold,
                Margin = new Thickness(0, 8, 0, 4)
            };
        }

        public static TextBlock Note(string text)
        {
            return new TextBlock
            {
                Text = text,
                TextWrapping = TextWrapping.Wrap,
                Foreground = Brushes.DimGray,
                Margin = new Thickness(0, 0, 0, 6)
            };
        }

        public static TextBlock Label(string text)
        {
            return new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 0, 8, 0)
            };
        }

        public static TextBlock Unit(string text)
        {
            return new TextBlock
            {
                Text = text,
                VerticalAlignment = VerticalAlignment.Center,
                Foreground = Brushes.DimGray,
                Margin = new Thickness(6, 0, 0, 0)
            };
        }

        public static TextBox TextBox(string text, double minWidth)
        {
            return new TextBox
            {
                Text = text ?? string.Empty,
                MinWidth = minWidth,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            };
        }

        public static Button Button(string text, RoutedEventHandler onClick)
        {
            var button = new Button
            {
                Content = text,
                MinWidth = 96,
                Padding = new Thickness(10, 4, 10, 4),
                Margin = new Thickness(8, 0, 0, 0)
            };

            if (onClick != null) button.Click += onClick;
            return button;
        }

        public static CheckBox CheckBox(string text, bool isChecked)
        {
            return new CheckBox
            {
                Content = text,
                IsChecked = isChecked,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 4, 0, 4)
            };
        }

        public static ComboBox ComboBox(IList<string> items, int selectedIndex)
        {
            var combo = new ComboBox
            {
                MinWidth = 200,
                VerticalAlignment = VerticalAlignment.Center,
                Margin = new Thickness(0, 2, 0, 2)
            };

            foreach (string item in items) combo.Items.Add(item);
            combo.SelectedIndex = selectedIndex;
            return combo;
        }

        /// <summary>A three-column form: label, editor, unit.</summary>
        public static Grid Form()
        {
            var grid = new Grid();
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = new GridLength(1, GridUnitType.Star) });
            grid.ColumnDefinitions.Add(new ColumnDefinition { Width = GridLength.Auto });
            return grid;
        }

        public static void AddRow(Grid form, string label, UIElement editor, string unit)
        {
            int row = form.RowDefinitions.Count;
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            TextBlock labelBlock = Label(label);
            Grid.SetRow(labelBlock, row);
            Grid.SetColumn(labelBlock, 0);
            form.Children.Add(labelBlock);

            Grid.SetRow(editor, row);
            Grid.SetColumn(editor, 1);
            form.Children.Add(editor);

            if (!string.IsNullOrEmpty(unit))
            {
                TextBlock unitBlock = Unit(unit);
                Grid.SetRow(unitBlock, row);
                Grid.SetColumn(unitBlock, 2);
                form.Children.Add(unitBlock);
            }
        }

        /// <summary>Adds an element that spans the whole form width.</summary>
        public static void AddRow(Grid form, UIElement element)
        {
            int row = form.RowDefinitions.Count;
            form.RowDefinitions.Add(new RowDefinition { Height = GridLength.Auto });

            Grid.SetRow(element, row);
            Grid.SetColumn(element, 0);
            Grid.SetColumnSpan(element, 3);
            form.Children.Add(element);
        }
    }
}
