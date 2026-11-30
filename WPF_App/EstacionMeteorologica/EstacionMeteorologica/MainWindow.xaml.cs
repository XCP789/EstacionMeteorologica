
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

using System.Windows.Media.Animation;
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
        private readonly List<DateTime> _temperatureTimes = new();
        private readonly List<bool> _lightHistory = new();
        private readonly List<DateTime> _lightHistoryTimes = new();
        private bool? _lastLightState;
        private DateTime _lightStateSince = DateTime.Now;
        private int _lightReadings;
        private int _lightOnReadings;
        private int _lightChanges;

        private bool _readingInProgress;
        private bool _demoMode = true;

        private double _temperature = 24.8;
        private double _humidity = 62;
        private double _pressure = 1013.2;
        private double _windSpeed = 12;
        private double _solarRadiation = 1;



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
            double t = _temperature;   // °C
            double rh = _humidity;     // %
            double v = _windSpeed;     // km/h

            double sensacion;
            string explicacion;

            if (t <= 10.0 && v > 4.8)
            {
                // Frío con viento: fórmula de enfriamiento por viento (NWS / Environment Canada)
                double v016 = Math.Pow(v, 0.16);
                sensacion = 13.12 + 0.6215 * t - 11.37 * v016 + 0.3965 * t * v016;
                sensacion = Math.Min(sensacion, t);
                explicacion = $"Enfriamiento por viento: con {v:F0} km/h el cuerpo pierde calor más rápido.";
            }
            else if (t >= 26.7)
            {
                // Calor: índice de calor de la NOAA (temperatura + humedad)
                sensacion = CalcularIndiceDeCalor(t, rh);
                explicacion = $"Índice de calor: combina la temperatura con la humedad ({rh:F0} %).";
            }
            else
            {
                // Rango templado: temperatura aparente de Steadman (humedad + viento)
                double e = rh / 100.0 * 6.105 * Math.Exp(17.27 * t / (237.7 + t));
                sensacion = t + 0.33 * e - 0.70 * (v / 3.6) - 4.00;
                explicacion = $"Temperatura aparente: combina la humedad ({rh:F0} %) y el viento ({v:F0} km/h).";
            }

            double diferencia = sensacion - t;

            FeelsLikeValue.Text =
                $"{sensacion.ToString("F1", CultureInfo.CurrentCulture)} °C";

            FeelsLikeDelta.Text = Math.Abs(diferencia) < 0.5
                ? "Prácticamente igual a la temperatura real"
                : $"{(diferencia > 0 ? "+" : "−")}{Math.Abs(diferencia):F1} °C respecto a la temperatura real";

            (string nivel, Color color) = ClasificarSensacion(sensacion);
            FeelsLikeLevel.Text = nivel;
            FeelsLikeLevel.Foreground = new SolidColorBrush(color);
            FeelsLikeDescription.Text = explicacion;

            // Mueve el punto blanco sobre la escala de -10 °C a 50 °C
            double posicion = Math.Clamp((sensacion + 10.0) / 60.0, 0.0, 1.0);
            FeelsLikeLeft.Width = new GridLength(posicion, GridUnitType.Star);
            FeelsLikeRight.Width = new GridLength(1.0 - posicion, GridUnitType.Star);
        }

        // Índice de calor (NWS): primero la fórmula simple y, si pasa de 80 °F,
        // la regresión de Rothfusz con sus dos ajustes.
        private static double CalcularIndiceDeCalor(double tC, double rh)
        {
            double f = tC * 9.0 / 5.0 + 32.0;

            double hi = 0.5 * (f + 61.0 + (f - 68.0) * 1.2 + rh * 0.094);

            if (hi >= 80.0)
            {
                hi = -42.379
                    + 2.04901523 * f
                    + 10.14333127 * rh
                    - 0.22475541 * f * rh
                    - 0.00683783 * f * f
                    - 0.05481717 * rh * rh
                    + 0.00122874 * f * f * rh
                    + 0.00085282 * f * rh * rh
                    - 0.00000199 * f * f * rh * rh;

                if (rh < 13 && f >= 80 && f <= 112)
                    hi -= (13 - rh) / 4.0 * Math.Sqrt((17 - Math.Abs(f - 95)) / 17.0);
                else if (rh > 85 && f >= 80 && f <= 87)
                    hi += (rh - 85) / 10.0 * ((87 - f) / 5.0);
            }

            return (hi - 32.0) * 5.0 / 9.0;
        }

        private static (string Nivel, Color Color) ClasificarSensacion(double s)
        {
            if (s < -10) return ("Frío extremo", Color.FromRgb(96, 165, 250));
            if (s < 0) return ("Muy frío", Color.FromRgb(96, 165, 250));
            if (s < 10) return ("Frío", Color.FromRgb(34, 211, 238));
            if (s < 18) return ("Fresco", Color.FromRgb(45, 212, 191));
            if (s < 27) return ("Confortable", Color.FromRgb(52, 211, 153));
            if (s < 32) return ("Calor: precaución", Color.FromRgb(250, 204, 21));
            if (s < 41) return ("Calor: precaución extrema", Color.FromRgb(251, 146, 60));
            if (s < 54) return ("Calor: peligro", Color.FromRgb(239, 68, 68));
            return ("Calor: peligro extremo", Color.FromRgb(185, 28, 28));
        }




        private void UpdateWeatherIcon()
        {
            bool deDia = EsHorarioDiurno();
            bool hayLuz = _solarRadiation >= 0.5;

            if (deDia && hayLuz)
            {
                WeatherIcon.Text = "☀️";
                TodayCondition.Text = "Día con luz solar";
            }
            else if (deDia)
            {
                WeatherIcon.Text = "☁️";
                TodayCondition.Text = "Día nublado o con sombra";
            }
            else if (hayLuz)
            {
                WeatherIcon.Text = "💡";
                TodayCondition.Text = "Noche con luz artificial";
            }
            else
            {
                WeatherIcon.Text = "🌙";
                TodayCondition.Text = "Horario nocturno";
            }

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

            LastUpdate.Text = DateTime.Now.ToString("HH:mm:ss");

            RenderChart();
            UpdateLightCard();
            UpdateHumidityArc();
            UpdateWindArc();
            UpdateWeatherIcon();
            UpdateFeelsLike();
        }
        private static bool EsHorarioDiurno() =>
    DateTime.Now.Hour >= 6 && DateTime.Now.Hour < 20;

        // Tarjeta de luz: el sensor manda 1 (hay luz) o 0 (sin luz)
        private void UpdateLightCard()
        {
            bool hayLuz = _solarRadiation >= 0.5;
            bool deDia = EsHorarioDiurno();
            DateTime ahora = DateTime.Now;

            // Historial de las últimas 30 lecturas
            _lightHistory.Add(hayLuz);
            _lightHistoryTimes.Add(ahora);
            if (_lightHistory.Count > 30)
            {
                _lightHistory.RemoveAt(0);
                _lightHistoryTimes.RemoveAt(0);
            }

            _lightReadings++;
            if (hayLuz)
                _lightOnReadings++;

            // Solo cuando cambia el estado se reinicia el contador y la animación
            if (_lastLightState != hayLuz)
            {
                if (_lastLightState.HasValue)
                    _lightChanges++;

                _lastLightState = hayLuz;
                _lightStateSince = ahora;
                AnimarIconoLuz(hayLuz);
            }

            LightBadge.Text = deDia ? "DE DÍA" : "DE NOCHE";

            if (hayLuz)
            {
                LightStateText.Text = "HAY LUZ";
                LightStateText.Foreground = new SolidColorBrush(Color.FromRgb(255, 209, 102));
                LightStateDetail.Text = deDia
                    ? "El sensor está recibiendo luz del día"
                    : "Hay luz aunque es de noche (posible luz artificial)";
            }
            else
            {
                LightStateText.Text = "SIN LUZ";
                LightStateText.Foreground = new SolidColorBrush(Color.FromRgb(147, 197, 253));
                LightStateDetail.Text = deDia
                    ? "Está nublado o el sensor quedó a la sombra"
                    : "Oscuridad, horario nocturno";
            }

            LightSinceText.Text =
                $"Desde las {_lightStateSince:HH:mm} · {FormatearDuracion(ahora - _lightStateSince)}";

            // Línea de tiempo: amarillo = luz, azul = sin luz, tenue = sin dato aún
            var luzBrush = new SolidColorBrush(Color.FromRgb(255, 200, 87));
            var oscuroBrush = new SolidColorBrush(Color.FromRgb(37, 70, 111));
            var vacioBrush = new SolidColorBrush(Color.FromRgb(18, 40, 72));

            LightTimeline.Children.Clear();
            int vacios = 30 - _lightHistory.Count;

            for (int i = 0; i < 30; i++)
            {
                Brush fondo = i < vacios
                    ? vacioBrush
                    : (_lightHistory[i - vacios] ? luzBrush : oscuroBrush);

                LightTimeline.Children.Add(new Border
                {
                    Background = fondo,
                    CornerRadius = new CornerRadius(2),
                    Margin = new Thickness(1, 0, 1, 0)
                });
            }

            LightTimelineStart.Text = _lightHistoryTimes[0].ToString("HH:mm:ss");

            // Resumen desde que se abrió la app
            LightPercent.Text = $"{100.0 * _lightOnReadings / _lightReadings:F0} %";
            LightChanges.Text = _lightChanges.ToString();
            LightCount.Text = _lightReadings.ToString();
        }

        private static string FormatearDuracion(TimeSpan d)
        {
            if (d.TotalMinutes < 1)
                return "hace menos de 1 min";
            if (d.TotalHours < 1)
                return $"hace {(int)d.TotalMinutes} min";
            return $"hace {(int)d.TotalHours} h {d.Minutes} min";
        }

        // Cambia entre sol y luna con un fundido; el sol gira y su halo "respira"
        private void AnimarIconoLuz(bool hayLuz)
        {
            var fundido = TimeSpan.FromMilliseconds(600);

            SunGroup.BeginAnimation(OpacityProperty,
                new DoubleAnimation(hayLuz ? 1 : 0, fundido));
            MoonGroup.BeginAnimation(OpacityProperty,
                new DoubleAnimation(hayLuz ? 0 : 1, fundido));

            if (hayLuz)
            {
                SunRaysRotation.BeginAnimation(RotateTransform.AngleProperty,
                    new DoubleAnimation(0, 360, TimeSpan.FromSeconds(30))
                    {
                        RepeatBehavior = RepeatBehavior.Forever
                    });

                SunGlow.BeginAnimation(OpacityProperty,
                    new DoubleAnimation(0.5, 1, TimeSpan.FromSeconds(1.8))
                    {
                        AutoReverse = true,
                        RepeatBehavior = RepeatBehavior.Forever
                    });
            }
            else
            {
                SunRaysRotation.BeginAnimation(RotateTransform.AngleProperty, null);
                SunGlow.BeginAnimation(OpacityProperty, null);
            }
        }

        // Dibuja un arco que empieza arriba y cubre "porcentaje" (0 a 1) del círculo
        private static void AplicarArco(Ellipse arco, double porcentaje, double diametroPorDefecto)
        {
            porcentaje = Math.Clamp(porcentaje, 0.0, 1.0);

            if (porcentaje < 0.01)
            {
                arco.Visibility = Visibility.Hidden;
                return;
            }

            arco.Visibility = Visibility.Visible;

            double grosor = arco.StrokeThickness;
            double ancho = arco.ActualWidth > 0 ? arco.ActualWidth : diametroPorDefecto;

            // StrokeDashArray se mide en "grosores de línea", no en píxeles
            double circunferencia = Math.PI * (ancho - grosor) / grosor;

            // Se resta 1 porque las puntas redondas agregan medio grosor de cada lado
            double largo = Math.Max(0.01, circunferencia * porcentaje - 1);

            arco.StrokeDashArray = new DoubleCollection { largo, circunferencia };
        }

        private void UpdateHumidityArc()
        {
            AplicarArco(HumidityArc, _humidity / 100.0, 135);

            (string texto, Color color) = _humidity switch
            {
                < 30 => ("Ambiente seco", Color.FromRgb(251, 146, 60)),
                < 60 => ("Humedad confortable", Color.FromRgb(34, 211, 238)),
                < 80 => ("Ambiente húmedo", Color.FromRgb(59, 130, 246)),
                _ => ("Muy húmedo", Color.FromRgb(139, 92, 246))
            };

            HumidityArc.Stroke = new SolidColorBrush(color);
            HumidityLevel.Text = texto;
        }

        private void UpdateWindArc()
        {
            const double maxKmh = 60.0;
            AplicarArco(WindArc, _windSpeed / maxKmh, 180);
            WindDescription.Text = DescribirViento(_windSpeed);
        }

        private static string DescribirViento(double kmh) => kmh switch
        {
            < 1 => "Calma · Beaufort 0",
            < 6 => "Ventolina · Beaufort 1",
            < 12 => "Brisa muy débil · Beaufort 2",
            < 20 => "Brisa débil · Beaufort 3",
            < 29 => "Brisa moderada · Beaufort 4",
            < 39 => "Brisa fresca · Beaufort 5",
            < 50 => "Brisa fuerte · Beaufort 6",
            < 62 => "Viento fuerte · Beaufort 7",
            < 75 => "Temporal · Beaufort 8",
            _ => "Temporal fuerte · Beaufort 9+"
        };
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

            if (_random.NextDouble() < 0.12)
                _solarRadiation = _solarRadiation >= 0.5 ? 0 : 1;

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
            _temperatureTimes.Add(DateTime.Now);

            if (_temperatures.Count > 30)
            {
                _temperatures.RemoveAt(0);
                _temperatureTimes.RemoveAt(0);
            }

            RenderChart();
        }

        // Dibuja la gráfica directamente sobre el plano
        private void RenderChart()
        {
            if (TemperatureChart is null)
                return;

            // Encabezado: actual, mínima y máxima
            if (_temperatures.Count > 0)
            {
                ChartCurrent.Text = $"{_temperatures[^1]:F1} °C";
                ChartMin.Text = $"{_temperatures.Min():F1} °C";
                ChartMax.Text = $"{_temperatures.Max():F1} °C";
            }

            double width = TemperatureChart.ActualWidth;
            double height = TemperatureChart.ActualHeight;

            if (width < 120 || height < 60)
                return;

            TemperatureChart.Children.Clear();

            const double left = 44;    // espacio para los grados
            const double right = 10;
            const double top = 10;
            const double bottom = 22;  // espacio para las horas

            double chartWidth = width - left - right;
            double chartHeight = height - top - bottom;

            var gridBrush = new SolidColorBrush(Color.FromRgb(36, 58, 90));
            var labelBrush = new SolidColorBrush(Color.FromRgb(141, 170, 203));
            var lineColor = Color.FromRgb(56, 189, 248);

            // Escala vertical en números enteros (4 divisiones iguales)
            double min = 0, max = 40;
            if (_temperatures.Count > 0)
            {
                min = Math.Floor(_temperatures.Min() - 0.5);
                max = Math.Ceiling(_temperatures.Max() + 0.5);
            }
            double range = Math.Max(4, Math.Ceiling((max - min) / 4.0) * 4);
            min -= Math.Floor((range - (max - min)) / 2.0);
            max = min + range;

            // Líneas horizontales con su valor en °C
            for (int i = 0; i <= 4; i++)
            {
                double y = top + chartHeight * i / 4.0;
                double value = max - range * i / 4.0;

                var gridLine = new Line
                {
                    X1 = left,
                    X2 = width - right,
                    Y1 = y,
                    Y2 = y,
                    Stroke = gridBrush,
                    StrokeThickness = 1
                };
                if (i < 4)
                    gridLine.StrokeDashArray = new DoubleCollection { 3, 3 };
                TemperatureChart.Children.Add(gridLine);

                var label = new TextBlock
                {
                    Text = $"{value:F0}°",
                    Foreground = labelBrush,
                    FontSize = 10,
                    Width = left - 8,
                    TextAlignment = TextAlignment.Right
                };
                Canvas.SetLeft(label, 0);
                Canvas.SetTop(label, y - 7);
                TemperatureChart.Children.Add(label);
            }

            int count = _temperatures.Count;

            if (count < 2)
            {
                var waiting = new TextBlock
                {
                    Text = "Esperando más lecturas...",
                    Foreground = labelBrush,
                    FontSize = 11
                };
                Canvas.SetLeft(waiting, left + 10);
                Canvas.SetTop(waiting, top + chartHeight / 2 - 8);
                TemperatureChart.Children.Add(waiting);
                return;
            }

            // Coordenadas de cada lectura
            var points = new PointCollection();
            for (int i = 0; i < count; i++)
            {
                double x = left + chartWidth * i / (count - 1.0);
                double y = top + chartHeight * (max - _temperatures[i]) / range;
                points.Add(new Point(x, y));
            }

            // Relleno degradado bajo la línea
            var area = new Polygon
            {
                Fill = new LinearGradientBrush(
                    Color.FromArgb(90, lineColor.R, lineColor.G, lineColor.B),
                    Color.FromArgb(0, lineColor.R, lineColor.G, lineColor.B),
                    90)
            };
            foreach (Point p in points)
                area.Points.Add(p);
            area.Points.Add(new Point(points[^1].X, top + chartHeight));
            area.Points.Add(new Point(points[0].X, top + chartHeight));
            TemperatureChart.Children.Add(area);

            // Línea de temperatura
            TemperatureChart.Children.Add(new Polyline
            {
                Points = points,
                Stroke = new SolidColorBrush(lineColor),
                StrokeThickness = 2.5,
                StrokeLineJoin = PenLineJoin.Round
            });

            // Un punto pequeño por lectura
            foreach (Point p in points)
            {
                var dot = new Ellipse
                {
                    Width = 4,
                    Height = 4,
                    Fill = new SolidColorBrush(lineColor)
                };
                Canvas.SetLeft(dot, p.X - 2);
                Canvas.SetTop(dot, p.Y - 2);
                TemperatureChart.Children.Add(dot);
            }

            // Horas: primera, intermedia y última lectura
            int[] indices = count >= 3
                ? new[] { 0, count / 2, count - 1 }
                : new[] { 0, count - 1 };

            foreach (int i in indices)
            {
                var timeLabel = new TextBlock
                {
                    Text = _temperatureTimes[i].ToString("HH:mm:ss"),
                    Foreground = labelBrush,
                    FontSize = 10,
                    Width = 60
                };

                double x = points[i].X;
                if (i == 0)
                {
                    timeLabel.TextAlignment = TextAlignment.Left;
                    Canvas.SetLeft(timeLabel, x);
                }
                else if (i == count - 1)
                {
                    timeLabel.TextAlignment = TextAlignment.Right;
                    Canvas.SetLeft(timeLabel, x - 60);
                }
                else
                {
                    timeLabel.TextAlignment = TextAlignment.Center;
                    Canvas.SetLeft(timeLabel, x - 30);
                }

                Canvas.SetTop(timeLabel, top + chartHeight + 5);
                TemperatureChart.Children.Add(timeLabel);
            }

            // Marcador y valor de la lectura más reciente
            Point last = points[^1];

            var marker = new Ellipse
            {
                Width = 10,
                Height = 10,
                Fill = Brushes.White,
                Stroke = new SolidColorBrush(lineColor),
                StrokeThickness = 2
            };
            Canvas.SetLeft(marker, last.X - 5);
            Canvas.SetTop(marker, last.Y - 5);
            TemperatureChart.Children.Add(marker);

            var valueTag = new Border
            {
                Background = new SolidColorBrush(Color.FromRgb(14, 39, 80)),
                BorderBrush = new SolidColorBrush(lineColor),
                BorderThickness = new Thickness(1),
                CornerRadius = new CornerRadius(4),
                Padding = new Thickness(6, 2, 6, 2),
                Child = new TextBlock
                {
                    Text = $"{_temperatures[^1]:F1} °C",
                    Foreground = Brushes.White,
                    FontSize = 11,
                    FontWeight = FontWeights.SemiBold
                }
            };
            valueTag.Measure(new Size(double.PositiveInfinity, double.PositiveInfinity));

            double tagX = Math.Max(left, Math.Min(last.X - valueTag.DesiredSize.Width - 8,
                                                  width - valueTag.DesiredSize.Width));
            double tagY = Math.Max(0, last.Y - valueTag.DesiredSize.Height - 6);

            Canvas.SetLeft(valueTag, tagX);
            Canvas.SetTop(valueTag, tagY);
            TemperatureChart.Children.Add(valueTag);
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
