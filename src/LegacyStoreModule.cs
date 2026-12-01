using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;

namespace LegacyLab8.Store
{
    public class StoreOrderManager
    {
        private readonly List<Dictionary<string, object>> _products = new();
        private readonly List<Dictionary<string, object>> _orders = new();
        private readonly List<string> _auditLog = new();
        private int _nextProductId = 1;
        private int _nextOrderId = 1;
        private double _defaultTaxRate = 0.20;
        private string _currency = "UAH";

        // --- CRUD для товарів (з дублюванням валідації та логування) ---
        public int CreateProduct(string name, double price, int stock, string category)
        {
            if (string.IsNullOrWhiteSpace(name) || name.Length < 2)
                throw new ArgumentException("Invalid product name");
            if (price <= 0 || double.IsNaN(price) || double.IsInfinity(price))
                throw new ArgumentException("Invalid product price");
            if (stock < 0)
                throw new ArgumentException("Invalid product stock");
            if (string.IsNullOrWhiteSpace(category))
                category = "General";

            var product = new Dictionary<string, object>
            {
                ["Id"] = _nextProductId++,
                ["Name"] = name.Trim(),
                ["Price"] = price,
                ["Stock"] = stock,
                ["Category"] = category.Trim(),
                ["Active"] = true
            };
            _products.Add(product);
            _auditLog.Add($"{DateTime.UtcNow:O} | CREATE_PRODUCT | Id={product["Id"]} | Name={product["Name"]} | Price={price}");
            return (int)product["Id"];
        }

        public Dictionary<string, object>? GetProduct(int id)
        {
            foreach (var p in _products)
            {
                if ((int)p["Id"] == id && (bool)p["Active"])
                    return p;
            }
            return null;
        }

        public bool UpdateProduct(int id, string name, double price, int stock, string category)
        {
            Dictionary<string, object>? target = null;
            foreach (var p in _products)
            {
                if ((int)p["Id"] == id && (bool)p["Active"])
                {
                    target = p;
                    break;
                }
            }
            if (target == null) return false;

            // Duplicate validation logic (повторює перевірки з CreateProduct)
            if (string.IsNullOrWhiteSpace(name) || name.Length < 2)
                throw new ArgumentException("Invalid product name");
            if (price <= 0 || double.IsNaN(price) || double.IsInfinity(price))
                throw new ArgumentException("Invalid product price");
            if (stock < 0)
                throw new ArgumentException("Invalid product stock");
            if (string.IsNullOrWhiteSpace(category))
                category = "General";

            target["Name"] = name.Trim();
            target["Price"] = price;
            target["Stock"] = stock;
            target["Category"] = category.Trim();

            // Duplicate audit log formatting
            _auditLog.Add($"{DateTime.UtcNow:O} | UPDATE_PRODUCT | Id={target["Id"]} | Name={target["Name"]} | Price={price}");
            return true;
        }

        public bool DeleteProduct(int id)
        {
            foreach (var p in _products)
            {
                if ((int)p["Id"] == id && (bool)p["Active"])
                {
                    p["Active"] = false;
                    _auditLog.Add($"{DateTime.UtcNow:O} | DELETE_PRODUCT | Id={id} | Name={p["Name"]} | Price={p["Price"]}");
                    return true;
                }
            }
            return false;
        }

        // --- LONG METHOD: обробка замовлення, знижки, податки, склад, статус і звіт в одному методі ---
        public string ProcessOrder(
            string customerName,
            string customerTier,
            List<(int ProductId, int Quantity)> items,
            string? promoCode,
            bool expressDelivery,
            bool isCorporate)
        {
            if (string.IsNullOrWhiteSpace(customerName))
                throw new ArgumentException("Customer name is required");
            if (items == null || items.Count == 0)
                throw new ArgumentException("Order must contain at least one item");

            double subtotal = 0;
            int totalUnits = 0;
            var lineSummaries = new List<string>();

            foreach (var item in items)
            {
                Dictionary<string, object>? found = null;
                foreach (var p in _products)
                {
                    if ((int)p["Id"] == item.ProductId && (bool)p["Active"])
                    {
                        found = p;
                        break;
                    }
                }

                if (found == null)
                    throw new InvalidOperationException($"Product {item.ProductId} not found");
                if (item.Quantity <= 0)
                    throw new ArgumentException($"Invalid quantity for product {item.ProductId}");

                int currentStock = (int)found["Stock"];
                if (currentStock < item.Quantity)
                    throw new InvalidOperationException($"Insufficient stock for product {found["Name"]}");

                double unitPrice = (double)found["Price"];
                string category = (string)found["Category"];
                double lineTotal = unitPrice * item.Quantity;

                if (category.Equals("Electronics", StringComparison.OrdinalIgnoreCase) && item.Quantity >= 3)
                {
                    lineTotal *= 0.92;
                }
                else if (category.Equals("Books", StringComparison.OrdinalIgnoreCase) && item.Quantity >= 5)
                {
                    lineTotal *= 0.90;
                }
                else if (category.Equals("Food", StringComparison.OrdinalIgnoreCase) && item.Quantity >= 10)
                {
                    lineTotal *= 0.95;
                }

                found["Stock"] = currentStock - item.Quantity;
                subtotal += lineTotal;
                totalUnits += item.Quantity;
                lineSummaries.Add($"- {found["Name"]} x{item.Quantity} = {lineTotal.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            }

            double discountRate = 0.0;
            if (!string.IsNullOrWhiteSpace(customerTier))
            {
                switch (customerTier.ToUpperInvariant())
                {
                    case "VIP":
                        discountRate += subtotal > 5000 ? 0.15 : 0.10;
                        break;
                    case "GOLD":
                        discountRate += subtotal > 3000 ? 0.10 : 0.05;
                        break;
                    case "SILVER":
                        discountRate += totalUnits >= 5 ? 0.05 : 0.02;
                        break;
                    default:
                        discountRate += 0.0;
                        break;
                }
            }

            if (!string.IsNullOrWhiteSpace(promoCode))
            {
                string code = promoCode.Trim().ToUpperInvariant();
                if (code == "SAVE10" && subtotal >= 1000)
                    discountRate += 0.10;
                else if (code == "WELCOME5")
                    discountRate += 0.05;
                else if (code == "BIGORDER20" && subtotal >= 10000)
                    discountRate += 0.20;
            }

            if (discountRate > 0.35)
                discountRate = 0.35;

            double discountAmount = subtotal * discountRate;
            double afterDiscount = subtotal - discountAmount;

            double deliveryFee = 0.0;
            if (expressDelivery)
            {
                deliveryFee = afterDiscount >= 5000 ? 0.0 : 150.0;
            }
            else
            {
                deliveryFee = afterDiscount >= 2000 ? 0.0 : 70.0;
            }

            double taxRate = isCorporate ? _defaultTaxRate * 0.8 : _defaultTaxRate;
            double taxAmount = (afterDiscount + deliveryFee) * taxRate;
            double grandTotal = afterDiscount + deliveryFee + taxAmount;

            int orderId = _nextOrderId++;
            var orderRecord = new Dictionary<string, object>
            {
                ["Id"] = orderId,
                ["CustomerName"] = customerName.Trim(),
                ["CustomerTier"] = customerTier ?? "STANDARD",
                ["Subtotal"] = subtotal,
                ["DiscountAmount"] = discountAmount,
                ["DeliveryFee"] = deliveryFee,
                ["TaxAmount"] = taxAmount,
                ["Total"] = grandTotal,
                ["Status"] = "CONFIRMED"
            };
            _orders.Add(orderRecord);
            _auditLog.Add($"{DateTime.UtcNow:O} | CREATE_ORDER | OrderId={orderId} | Total={grandTotal:F2}");

            var sb = new StringBuilder();
            sb.AppendLine($"ORDER #{orderId} | STATUS: CONFIRMED");
            sb.AppendLine($"Customer: {customerName.Trim()} ({(string.IsNullOrWhiteSpace(customerTier) ? "STANDARD" : customerTier)})");
            foreach (var line in lineSummaries)
                sb.AppendLine(line);
            sb.AppendLine($"Subtotal: {subtotal.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"Discount: -{discountAmount.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"Delivery: {deliveryFee.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"Tax: {taxAmount.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            sb.AppendLine($"TOTAL: {grandTotal.ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            return sb.ToString();
        }

        // Duplicate revenue calculation (повторює логіку підрахунку сум і податків)
        public double CalculateTotalRevenueWithTax(bool includeUnconfirmed)
        {
            double total = 0;
            foreach (var order in _orders)
            {
                string status = (string)order["Status"];
                if (!includeUnconfirmed && status != "CONFIRMED")
                    continue;

                double subtotal = (double)order["Subtotal"];
                double discountAmount = (double)order["DiscountAmount"];
                double deliveryFee = (double)order["DeliveryFee"];
                double afterDiscount = subtotal - discountAmount;
                double taxAmount = (afterDiscount + deliveryFee) * _defaultTaxRate;
                total += afterDiscount + deliveryFee + taxAmount;
            }
            return total;
        }

        public string GenerateDailySummaryReport()
        {
            var sb = new StringBuilder();
            sb.AppendLine("=== DAILY STORE SUMMARY ===");
            sb.AppendLine($"Active products count: {_products.Count}");
            sb.AppendLine($"Orders count: {_orders.Count}");
            sb.AppendLine($"Audit entries: {_auditLog.Count}");
            sb.AppendLine($"Revenue (confirmed): {CalculateTotalRevenueWithTax(false).ToString("F2", CultureInfo.InvariantCulture)} {_currency}");
            return sb.ToString();
        }
    }
}