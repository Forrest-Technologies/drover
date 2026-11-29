var host = UnoPlatformHostBuilder.Create()
    .App(() => new DroverHand.Native.App())
    .UseAppleUIKit()
    .Build();

host.Run();
