using System.Diagnostics;
using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Terminal.Gui.App;
using Terminal.Gui.Configuration;
using Terminal.Gui.Drawing;
using Terminal.Gui.Drivers;
using Terminal.Gui.ViewBase;
using Terminal.Gui.Views;

namespace TestApp
{
  internal class Program
  {
    static void Main(string[] args)
    {
      //ConfigurationManager.Enable(ConfigLocations.All);
      using IApplication app = Application.Create().Init(); //DriverRegistry.Names.DOTNET);
      {
        //var firstView = new Runnable()
        //{
        //  Title = "First View",
        //  X = 0,
        //  Y = 0,
        //  Width = Dim.Fill(),
        //  Height = Dim.Fill(),
        //};

        //var refreshButton = new Button()
        //{
        //  Text = "_Refresh",
        //  X = Pos.Center(),
        //  Y = Pos.Center(),
        //};
        ////refreshButton.Accepted += async (sender, args) => await LoadSystemInfoAsync();
        //refreshButton.Accepted += (_, e) =>
        //{
        //  e.Handled = true;
        //};
        //refreshButton.Accepting += (_, e) =>
        //{
        //  e.Handled = true;
        //};
        //refreshButton.Activating += (_, e) =>
        //{
        //  e.Handled = true;
        //};

        //firstView.Add(refreshButton);

        //app.Run(firstView);

        //var exampleWindow = new ExampleWindow();
        var exampleWindow = new FirstWindow();
        string? userName = app.Run(exampleWindow) as string;
      }
    }
  }

  public class FirstWindow : Window
  {
    public FirstWindow()
    {
      Title = "First View";
      X = 0;
      Y = 0;
      Width = Dim.Fill();
      Height = Dim.Fill();

      var refreshButton = new Button()
      {
        Text = "_Refresh",
        X = Pos.Center(),
        Y = Pos.Center(),
        IsDefault = true,
      };
      refreshButton.Accepted += (_, e) =>
      {
        MessageBox.Query(App!, "Done", "Button Triggered", "Ok");
        e.Handled = true;
      };
      refreshButton.Accepting += (_, e) =>
      {
        MessageBox.Query(App!, "Done", "Button Triggered", "Ok"); 
        //e.Handled = true;
      };
      //refreshButton.Activating += (_, e) => { e.Handled = true; };

      Add(refreshButton);
    }
  }

  // Defines a top-level window with border and title
  public class ExampleWindow : Window
  {
    public ExampleWindow()
    {
      //BorderStyle = LineStyle.Single;
      Title = "First View";
      X = 0;
      Y = 0;
      Width = Dim.Fill();
      Height = Dim.Fill();

      var btnLogin = new Button
      {
        Text = "Login",
        //Y = Pos.Bottom(passwordLabel) + 1,
        Y = Pos.Center(),

        // center the login button horizontally
        X = Pos.Center(),
        IsDefault = true
      };

      // When login button is clicked display a message popup
      btnLogin.Accepting += (s, e) =>
      {
        MessageBox.Query(App!, "Done", "Button Triggered", "Ok");
        e.Handled = true;
      };

      // Add the views to the Window
      //Add(usernameLabel, userNameText, passwordLabel, passwordText, btnLogin);
      Add(btnLogin);
    }
  }

}
