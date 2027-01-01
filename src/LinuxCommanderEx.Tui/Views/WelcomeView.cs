using System;
using System.Collections.Generic;
using System.Text;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace LinuxCommanderEx.Tui.Views
{
  internal class WelcomeView : BaseView
  {
    public WelcomeView() : base()
    {
      Title = " Welcome to Linux Commander Ex ";
      //X = 0;
      //Y = 0;
      //Width = Dim.Fill();
      //Height = Dim.Fill();
      var welcomeLabel = new Label()
      {
        Text = "Welcome to Linux Commander Ex!\n\n" +
               "This application is designed to help you manage your Linux system with ease.\n\n" +
               "Use the menu options to navigate through different features and tools.\n\n" +
               "Press any key to continue...",
        X = Pos.Center(),
        Y = Pos.Center(),
        Width = Dim.Percent(80),
        Height = Dim.Fill(),
        TextAlignment = Alignment.Center,
      };
      this.Add(welcomeLabel);
    }
  } 
}
