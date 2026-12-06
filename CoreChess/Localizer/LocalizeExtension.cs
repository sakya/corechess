namespace CoreChess.Localizer
{
    using System;
    using Avalonia.Data;
    using Avalonia.Markup.Xaml;
    
    public class LocalizeExtension : MarkupExtension
    {
        public LocalizeExtension(string key)
        {
            this.Key = key;
        }

        public string Key { get; set; }

        public string Context { get; set; }

        public override object ProvideValue(IServiceProvider serviceProvider)
        {
            var keyToUse = Key;
            if (!string.IsNullOrWhiteSpace(Context))
                keyToUse = $"{Context}/{Key}";

            // Compiled binding to the Localizer indexer: updated when the language changes
            return CompiledBinding.Create<Localizer, string>(l => l[keyToUse],
                source: Localizer.Instance,
                mode: BindingMode.OneWay);
        }
    }
}
