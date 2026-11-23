
using System;
using System.Collections.Generic;
using System.Globalization;
using System.Net.Http;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Shapes;
using System.Windows.Threading;
using System.Linq;
using System.Windows.Controls;

using System.Globalization;
using MQTTnet;
using MQTTnet.Client;
using System.Text.Json;
using System.Text;
using Microsoft.Data.Sqlite;


namespace EstacionMeteorologica
{
    public class ClimaDatos
    {
        public float temperature { get; set; }
        public float humidity { get; set; }
        public float pressure { get; set; }
        public float windSpeed { get; set; }
        public float solarRadiation { get; set; }
    }
    public partial class MainWindow : Window
    {
        private IMqttClient _mqttClient;

        private readonly HttpClient _httpClient = new()
        {
            Timeout = TimeSpan.FromSeconds(4)
        };
        private readonly DispatcherTimer _clockTimer = new();
        private readonly DispatcherTimer _demoTimer = new();
        private readonly DispatcherTimer _pollTimer = new();
        private readonly Random _random = new();

        private readonly List<double> _temperatures = new();

        private bool _readingInProgress;
        private bool _demoMode = true;

        private double _temperature = 24.8;
        private double _humidity = 62;
        private double _pressure = 1013.2;
        private double _windSpeed = 12;
        private double _solarRadiation = 450;



        private readonly CultureInfo spanish =
            CultureInfo.GetCultureInfo("es-MX");

        private void ClockTimer_Tick(object? sender, EventArgs e)
        {
            ClockValue.Text = DateTime.Now.ToString("HH:mm", spanish);
            DateValue.Text = DateTime.Now.ToString(
                "dddd, dd 'de' MMMM", spanish);
        }



        private void UpdateFeelsLike()
        {
            double t = _temperature;
            double rh = _humidity;

            // Fuera del rango apropiado, no presentamos
            // el indice de calor como una estimación fiable
            if (t < 26.7 || rh < 40)
            {
                FeelsLikeValue.Text = $"{t:F1} °C";
                FeelsLikeDescription.Text =
                    "Temperatura ambiente; índice de calor no aplicable";
                return;
            }

            // Formula NOAA: temperatura y humedad en unidades
           
            double f = t * 9.0 / 5.0 + 32.0;

            double hi = -42.379
                + 2.04901523 * f
                + 10.14333127 * rh
                - 0.22475541 * f * rh
                - 0.00683783 * f * f
                - 0.05481717 * rh * rh
                + 0.00122874 * f * f * rh
                + 0.00085282 * f * rh * rh
                - 0.00000199 * f * f * rh * rh;

            double feelsLikeC = (hi - 32.0) * 5.0 / 9.0;

            FeelsLikeValue.Text = $"{feelsLikeC:F1} °C";
            FeelsLikeDescription.Text = "Índice de calor estimado";
        }


        private void UpdateSolarBars()
        {
            Border[] bars =
            {
        SolarBar1, SolarBar2, SolarBar3, SolarBar4,
        SolarBar5, SolarBar6, SolarBar7
    };

            // La escala visual
            double intensity = Math.Clamp(
                _solarRadiation / 1000.0, 0.0, 1.0);

            int activeBars = (int)Math.Ceiling(
                intensity * bars.Length);

            Color color;

            if (intensity < 0.25)
                color = Color.FromRgb(59, 130, 246);  // Azul
            else if (intensity < 0.60)
                color = Color.FromRgb(34, 211, 238);  // Cian
            else if (intensity < 0.85)
                color = Color.FromRgb(250, 204, 21);  // Amarillo
            else
                color = Color.FromRgb(249, 115, 22);  // Naranja

            for (int i = 0; i < bars.Length; i++)
            {
                bool active = i < activeBars;

                bars[i].Background = new SolidColorBrush(
                    active ? color : Color.FromRgb(51, 75, 107));

                bars[i].Width = active ? 18 : 10;
                bars[i].Opacity = active ? 1.0 : 0.45;
            }
        }

        private void UpdateWeatherIcon()
        {
            int hour = DateTime.Now.Hour;

            if (hour < 6 || hour >= 20)
                WeatherIcon.Text = "🌙";
            else if (_solarRadiation >= 500)
                WeatherIcon.Text = "☀️";
            else if (_solarRadiation >= 100)
                WeatherIcon.Text = "🌤️";
            else
                WeatherIcon.Text = "☁️";

            TodayCondition.Text =
                hour < 6 || hour >= 20
                    ? "Horario nocturno"
                    : _solarRadiation >= 500
                        ? "Radiación solar elevada"
                        : _solarRadiation >= 100
                            ? "Radiación solar moderada"
                            : "Radiación solar baja";

            TodayConnection.Text = _demoMode
                ? "Modo demostración"
                : "Monitoreo de la estación";
        }


        public MainWindow()
        {
            InitializeComponent();
            InicializarBaseDeDatos();
            ConfigurarMQTT();
            _clockTimer.Interval = TimeSpan.FromSeconds(1);
            _clockTimer.Tick += ClockTimer_Tick;
            _clockTimer.Start();

            ClockTimer_Tick(this, EventArgs.Empty);

            _demoTimer.Interval = TimeSpan.FromSeconds(2);
            _demoTimer.Tick += DemoTimer_Tick;

            _pollTimer.Interval = TimeSpan.FromSeconds(3);
            _pollTimer.Tick += PollTimer_Tick;

            UpdateDisplay();
            AddTemperaturePoint(_temperature);
            

            //ConnectionStatus.Text = "MODO DEMO";
            //SystemMessage.Text = "Datos simulados para pruebas";
            //LastUpdate.Text = DateTime.Now.ToString("HH:mm:ss");

            //_demoTimer.Start();
        }
        private async void ConfigurarMQTT()
        {
            var mqttFactory = new MqttFactory();
            _mqttClient = mqttFactory.CreateMqttClient();

            var mqttClientOptions = new MqttClientOptionsBuilder()
                .WithTcpServer("broker.hivemq.com", 1883)
                .Build();

            // Evento que se dispara automáticamente cuando llega un mensaje de la estación
            _mqttClient.ApplicationMessageReceivedAsync += e =>
            {
                string payload = e.ApplicationMessage.ConvertPayloadToString();

                // Como MQTT funciona en un hilo secundario, usamos Dispatcher para actualizar la interfaz
                Dispatcher.Invoke(() =>
                {
                    try
                    {
                        var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };
                        var data = JsonSerializer.Deserialize<WeatherData>(payload, jsonOptions);
                        if (data != null)
                        {
                            _temperature = data.Temperature ?? _temperature;
                            _humidity = data.Humidity ?? _humidity;
                            _pressure = data.Pressure ?? _pressure;
                            _windSpeed = data.WindSpeed ?? _windSpeed;
                            _solarRadiation = data.SolarRadiation ?? _solarRadiation;

                            UpdateDisplay();
                            AddTemperaturePoint(_temperature);

                            // Aquí se llama al método de la base de datos (creado en el paso anterior)
                            GuardarLecturaEnBD(_temperature, _humidity, _pressure, _windSpeed, _solarRadiation);
                        }
                    }
                    catch { /* Ignora mensajes que no tengan formato JSON válido */ }
                });
                return System.Threading.Tasks.Task.CompletedTask;
            };

            // Inicia la conexión
            await _mqttClient.ConnectAsync(mqttClientOptions, System.Threading.CancellationToken.None);

            // Se suscribe al canal específico de la estación
            var mqttSubscribeOptions = mqttFactory.CreateSubscribeOptionsBuilder()
                .WithTopicFilter(f => { f.WithTopic("estacion/clima/datos"); })
                .Build();

            await _mqttClient.SubscribeAsync(mqttSubscribeOptions, System.Threading.CancellationToken.None);
        }

        // Actualiza toda la interfaz
        private void UpdateDisplay()
        {
            TemperatureValue.Text =
                $"{_temperature.ToString("F1", CultureInfo.CurrentCulture)} °C";

            HumidityValue.Text =
                $"{_humidity.ToString("F0", CultureInfo.CurrentCulture)} %";

            PressureValue.Text =
                $"{_pressure.ToString("F1", CultureInfo.CurrentCulture)} hPa";

            WindValue.Text =
                $"{_windSpeed.ToString("F1", CultureInfo.CurrentCulture)} km/h";

            SolarValue.Text =
                $"{_solarRadiation.ToString("F0", CultureInfo.CurrentCulture)} W/m²";

            LastUpdate.Text = DateTime.Now.ToString("HH:mm:ss");

            RenderChart();
            UpdateSolarBars();
            UpdateFeelsLike();
        }

        // simula lecturas
        private void DemoTimer_Tick(object? sender, EventArgs e)
        {
            _temperature = Math.Clamp(
                _temperature + (_random.NextDouble() - 0.5) * 0.8,
                10, 45);

            _humidity = Math.Clamp(
                _humidity + (_random.NextDouble() - 0.5) * 4,
                20, 95);

            _pressure = Math.Clamp(
                _pressure + (_random.NextDouble() - 0.5) * 1.2,
                970, 1040);

            _windSpeed = Math.Clamp(
                _windSpeed + (_random.NextDouble() - 0.5) * 3,
                0, 100);

            _solarRadiation = Math.Clamp(
                _solarRadiation + (_random.NextDouble() - 0.5) * 60,
                0, 1200);

            UpdateDisplay();
            AddTemperaturePoint(_temperature);
        }

        // conexión con el ESP32.
        private async void ConnectButton_Click(
            object sender, RoutedEventArgs e)
        {
            if (!Uri.TryCreate(
                Esp32Url.Text.Trim(),
                UriKind.Absolute,
                out Uri? uri)
                || (uri.Scheme != Uri.UriSchemeHttp
                    && uri.Scheme != Uri.UriSchemeHttps))
            {
                SystemMessage.Text = "Introduce una URL HTTP o HTTPS válida.";
                return;
            }

            _demoTimer.Stop();
            _demoMode = false;

            _pollTimer.Stop();
            _pollTimer.Start();

            ConnectionStatus.Text = "CONECTANDO";
            ConnectionDot.Fill = Brushes.Orange;
            SystemMessage.Text = "Intentando recibir datos del ESP32...";

            await ReadFromEsp32Async();
        }

        // Consulta
        private async void PollTimer_Tick(
            object? sender, EventArgs e)
        {
            await ReadFromEsp32Async();
        }

        private async System.Threading.Tasks.Task ReadFromEsp32Async()
        {
            if (_readingInProgress || _demoMode)
                return;

            _readingInProgress = true;

            try
            {
                string url = Esp32Url.Text.Trim();

                WeatherData? data =
                    await _httpClient.GetFromJsonAsync<WeatherData>(url);

                if (data is null)
                    throw new InvalidOperationException(
                        "El servidor no devolvió datos.");

                // Comprueba las lecturas recibidas 
                if (!IsValid(data.Temperature, -80, 85)
                    || !IsValid(data.Humidity, 0, 100)
                    || !IsValid(data.Pressure, 300, 1200)
                    || !IsValid(data.WindSpeed, 0, 300)
                    || !IsValid(data.SolarRadiation, 0, 2000))
                {
                    throw new InvalidOperationException(
                        "Faltan lecturas o hay valores fuera de rango.");
                }

                _temperature = data.Temperature!.Value;
                _humidity = data.Humidity!.Value;
                _pressure = data.Pressure!.Value;
                _windSpeed = data.WindSpeed!.Value;
                _solarRadiation = data.SolarRadiation!.Value;

                UpdateDisplay();
                AddTemperaturePoint(_temperature);

                ConnectionStatus.Text = "EN LÍNEA";
                ConnectionDot.Fill = Brushes.LimeGreen;
                SystemMessage.Text = "Datos recibidos correctamente.";
            }
            catch (Exception ex)
            {
                ConnectionStatus.Text = "SIN CONEXIÓN";
                ConnectionDot.Fill = Brushes.OrangeRed;

                SystemMessage.Text =
                    $"No se pudieron leer los datos: {ex.Message}";
            }
            finally
            {
                _readingInProgress = false;
            }
        }

        private static bool IsValid(
            double? value, double min, double max)
        {
            return value.HasValue
                && double.IsFinite(value.Value)
                && value.Value >= min
                && value.Value <= max;
        }

        // regresa al modo de demostración, que agregare con doritos 
        private void DemoButton_Click(
            object sender, RoutedEventArgs e)
        {
            _pollTimer.Stop();
            _demoMode = true;

            ConnectionStatus.Text = "MODO DEMO";
            ConnectionDot.Fill = Brushes.Orange;
            SystemMessage.Text = "Mostrando datos simulados.";

            _demoTimer.Start();
        }

        // Guarda las últimas 30 temperaturas para la gráfica
        private void AddTemperaturePoint(double value)
        {
            _temperatures.Add(value);

            if (_temperatures.Count > 30)
                _temperatures.RemoveAt(0);

            RenderChart();
        }

        // Dibuja la gráfica directamente sobre el plano
        private void RenderChart()
        {
            if (TemperatureChart is null)
                return;

            double width = TemperatureChart.ActualWidth;
            double height = TemperatureChart.ActualHeight;

            if (width < 20 || height < 20)
                return;

            TemperatureChart.Children.Clear();

            const double left = 8;
            const double right = 8;
            const double top = 8;
            const double bottom = 8;

            double chartWidth = width - left - right;
            double chartHeight = height - top - bottom;

           
            for (int i = 0; i < 5; i++)
            {
                double y = top + chartHeight * i / 4.0;

                var gridLine = new Line
                {
                    X1 = left,
                    X2 = width - right,
                    Y1 = y,
                    Y2 = y,
                    Stroke = new SolidColorBrush(
                        Color.FromRgb(45, 60, 80)),
                    StrokeThickness = 1
                };

                TemperatureChart.Children.Add(gridLine);
            }

            if (_temperatures.Count < 2)
                return;

            double min = _temperatures.Min();
            double max = _temperatures.Max();

            if (Math.Abs(max - min) < 0.1)
            {
                min -= 1;
                max += 1;
            }
            else
            {
                double padding = (max - min) * 0.15;
                min -= padding;
                max += padding;
            }

            var line = new Polyline
            {
                Stroke = new SolidColorBrush(
                    Color.FromRgb(56, 189, 248)),
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round
            };

            for (int i = 0; i < _temperatures.Count; i++)
            {
                double x = left
                    + chartWidth * i / (_temperatures.Count - 1.0);

                double y = top + chartHeight
                    * (max - _temperatures[i]) / (max - min);

                line.Points.Add(new Point(x, y));
            }

            TemperatureChart.Children.Add(line);

            // punto luminoso en la lectura más reciente
            Point last = line.Points[^1];

            var marker = new Ellipse
            {
                Width = 8,
                Height = 8,
                Fill = Brushes.White,
                Stroke = new SolidColorBrush(
                    Color.FromRgb(56, 189, 248)),
                StrokeThickness = 2
            };

            Canvas.SetLeft(marker, last.X - 4);
            Canvas.SetTop(marker, last.Y - 4);

            TemperatureChart.Children.Add(marker);
        }

        private void TemperatureChart_SizeChanged(
            object sender, SizeChangedEventArgs e)
        {
            RenderChart();
        }

        // Configura el nombre exacto de tu base de datos aquí
        private readonly string _cadenaConexion = "Data Source=estacion_clima.db";

        private void InicializarBaseDeDatos()
        {
            // Este método verifica que el archivo y la tabla existan. Si ya existen, no borra nada.
            using (var connection = new SqliteConnection(_cadenaConexion))
            {
                connection.Open();
                string createTableQuery = @"
                    CREATE TABLE IF NOT EXISTS Lecturas (
                        Id INTEGER PRIMARY KEY AUTOINCREMENT,
                        FechaHora TEXT NOT NULL,
                        Temperatura REAL,
                        Humedad REAL,
                        Presion REAL,
                        VelocidadViento REAL,
                        RadiacionSolar REAL
                    );";
                using (var command = new SqliteCommand(createTableQuery, connection))
                {
                    command.ExecuteNonQuery();
                }
            }
        }

        private void GuardarLecturaEnBD(double temp, double hum, double pres, double viento, double rad)
        {
            // Este método inserta una nueva fila con los datos de MQTT
            using (var connection = new SqliteConnection(_cadenaConexion))
            {
                connection.Open();
                string insertQuery = @"
                    INSERT INTO Lecturas (FechaHora, Temperatura, Humedad, Presion, VelocidadViento, RadiacionSolar)
                    VALUES (@FechaHora, @Temperatura, @Humedad, @Presion, @VelocidadViento, @RadiacionSolar);";

                using (var command = new SqliteCommand(insertQuery, connection))
                {
                    command.Parameters.AddWithValue("@FechaHora", DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"));
                    command.Parameters.AddWithValue("@Temperatura", temp);
                    command.Parameters.AddWithValue("@Humedad", hum);
                    command.Parameters.AddWithValue("@Presion", pres);
                    command.Parameters.AddWithValue("@VelocidadViento", viento);
                    command.Parameters.AddWithValue("@RadiacionSolar", rad);

                    command.ExecuteNonQuery();
                }
            }
        }

        protected override void OnClosed(EventArgs e)
        {
            _demoTimer.Stop();
            _pollTimer.Stop();
            _httpClient.Dispose();
            _clockTimer.Stop();
            base.OnClosed(e);
        }
    }

    // modelo de los datos recibidos desde el ESP32
    public class WeatherData
    {
        [JsonPropertyName("temperature")]
        public double? Temperature { get; set; }

        [JsonPropertyName("humidity")]
        public double? Humidity { get; set; }

        [JsonPropertyName("pressure")]
        public double? Pressure { get; set; }

        [JsonPropertyName("windSpeed")]
        public double? WindSpeed { get; set; }

        [JsonPropertyName("solarRadiation")]
        public double? SolarRadiation { get; set; }
    }
}
