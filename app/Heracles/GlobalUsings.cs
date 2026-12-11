global using System.IO;
global using System.Windows;
global using Heracles.Core;
global using Heracles.Support;
// The core's record of one emoji is called Emoji, and so is the namespace of
// the library that draws emoji in colour (Emoji.Wpf), which stands at the
// top and wins: "Emoji" written anywhere here is that namespace. So the
// core's record goes by this name in the app.
global using CoreEmoji = Heracles.Core.Emoji;
