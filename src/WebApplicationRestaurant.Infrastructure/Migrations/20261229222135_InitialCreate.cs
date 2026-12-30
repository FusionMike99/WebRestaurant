using System;
using Microsoft.EntityFrameworkCore.Migrations;
using Npgsql.EntityFrameworkCore.PostgreSQL.Metadata;

#nullable disable

namespace WebApplicationRestaurant.Infrastructure.Migrations;

/// <inheritdoc />
public partial class _20261229222135_InitialCreate : Migration
{
    /// <inheritdoc />
    protected override void Up(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.AlterDatabase()
            .Annotation("Npgsql:PostgresExtension:btree_gist", ",,");

        migrationBuilder.CreateTable(
            name: "asp_net_roles",
            columns: table => new
            {
                id = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                normalized_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                concurrency_stamp = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_roles", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "asp_net_users",
            columns: table => new
            {
                id = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                surname = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                normalized_user_name = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                normalized_email = table.Column<string>(type: "character varying(256)", maxLength: 256, nullable: true),
                email_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                password_hash = table.Column<string>(type: "text", nullable: true),
                security_stamp = table.Column<string>(type: "text", nullable: true),
                concurrency_stamp = table.Column<string>(type: "text", nullable: true),
                phone_number = table.Column<string>(type: "text", nullable: true),
                phone_number_confirmed = table.Column<bool>(type: "boolean", nullable: false),
                two_factor_enabled = table.Column<bool>(type: "boolean", nullable: false),
                lockout_end = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                lockout_enabled = table.Column<bool>(type: "boolean", nullable: false),
                access_failed_count = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_users", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "categories",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                normalized_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_categories", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "data_protection_keys",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                friendly_name = table.Column<string>(type: "text", nullable: true),
                xml = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_data_protection_keys", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "dish_units",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                normalized_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_dish_units", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "ingredient_units",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                normalized_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ingredient_units", x => x.id);
            });

        migrationBuilder.CreateTable(
            name: "menu_plans",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                plan_start_date = table.Column<DateOnly>(type: "date", nullable: false),
                plan_end_date = table.Column<DateOnly>(type: "date", nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_menu_plans", x => x.id);
                table.CheckConstraint("ck_menu_plans_valid_range", "plan_start_date <= plan_end_date");
            });

        migrationBuilder.CreateTable(
            name: "places",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                number = table.Column<int>(type: "integer", nullable: false),
                is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_places", x => x.id);
                table.CheckConstraint("ck_places_number_positive", "number > 0");
            });

        migrationBuilder.CreateTable(
            name: "asp_net_role_claims",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                role_id = table.Column<string>(type: "text", nullable: false),
                claim_type = table.Column<string>(type: "text", nullable: true),
                claim_value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_role_claims", x => x.id);
                table.ForeignKey(
                    name: "fk_asp_net_role_claims_asp_net_roles_role_id",
                    column: x => x.role_id,
                    principalTable: "asp_net_roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "asp_net_user_claims",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                user_id = table.Column<string>(type: "text", nullable: false),
                claim_type = table.Column<string>(type: "text", nullable: true),
                claim_value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_user_claims", x => x.id);
                table.ForeignKey(
                    name: "fk_asp_net_user_claims_asp_net_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "asp_net_user_logins",
            columns: table => new
            {
                login_provider = table.Column<string>(type: "text", nullable: false),
                provider_key = table.Column<string>(type: "text", nullable: false),
                provider_display_name = table.Column<string>(type: "text", nullable: true),
                user_id = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_user_logins", x => new { x.login_provider, x.provider_key });
                table.ForeignKey(
                    name: "fk_asp_net_user_logins_asp_net_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "asp_net_user_roles",
            columns: table => new
            {
                user_id = table.Column<string>(type: "text", nullable: false),
                role_id = table.Column<string>(type: "text", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_user_roles", x => new { x.user_id, x.role_id });
                table.ForeignKey(
                    name: "fk_asp_net_user_roles_asp_net_roles_role_id",
                    column: x => x.role_id,
                    principalTable: "asp_net_roles",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_asp_net_user_roles_asp_net_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "asp_net_user_tokens",
            columns: table => new
            {
                user_id = table.Column<string>(type: "text", nullable: false),
                login_provider = table.Column<string>(type: "text", nullable: false),
                name = table.Column<string>(type: "text", nullable: false),
                value = table.Column<string>(type: "text", nullable: true)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_asp_net_user_tokens", x => new { x.user_id, x.login_provider, x.name });
                table.ForeignKey(
                    name: "fk_asp_net_user_tokens_asp_net_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "order_ingredients",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                create_date = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                order_date = table.Column<DateOnly>(type: "date", nullable: false),
                status = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                user_id = table.Column<string>(type: "text", nullable: false),
                idempotency_key = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_ingredients", x => x.id);
                table.CheckConstraint("ck_order_ingredients_status_valid", "status IN (1, 2, 3)");
                table.ForeignKey(
                    name: "fk_order_ingredients_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "schedules",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                working_date = table.Column<DateOnly>(type: "date", nullable: false),
                user_id = table.Column<string>(type: "text", nullable: false),
                revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_schedules", x => x.id);
                table.ForeignKey(
                    name: "fk_schedules_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "dishes",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                normalized_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                weight = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                cost = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                category_id = table.Column<int>(type: "integer", nullable: false),
                dish_unit_id = table.Column<int>(type: "integer", nullable: false),
                is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                revision = table.Column<int>(type: "integer", nullable: false, defaultValue: 0),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_dishes", x => x.id);
                table.CheckConstraint("ck_dishes_cost_non_negative", "cost >= 0");
                table.CheckConstraint("ck_dishes_weight_positive", "weight > 0");
                table.ForeignKey(
                    name: "fk_dishes_categories_category_id",
                    column: x => x.category_id,
                    principalTable: "categories",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_dishes_dish_units_dish_unit_id",
                    column: x => x.dish_unit_id,
                    principalTable: "dish_units",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "ingredients",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                normalized_name = table.Column<string>(type: "character varying(150)", maxLength: 150, nullable: false),
                count = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false),
                delivery_date = table.Column<DateOnly>(type: "date", nullable: false),
                ingredient_unit_id = table.Column<int>(type: "integer", nullable: false),
                is_archived = table.Column<bool>(type: "boolean", nullable: false, defaultValue: false),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_ingredients", x => x.id);
                table.CheckConstraint("ck_ingredients_count_non_negative", "count >= 0");
                table.ForeignKey(
                    name: "fk_ingredients_ingredient_units_ingredient_unit_id",
                    column: x => x.ingredient_unit_id,
                    principalTable: "ingredient_units",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "orders",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                create_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                finish_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                amount = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false, defaultValue: 0m),
                status = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                place_id = table.Column<int>(type: "integer", nullable: false),
                user_id = table.Column<string>(type: "text", nullable: false),
                idempotency_key = table.Column<Guid>(type: "uuid", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_orders", x => x.id);
                table.CheckConstraint("ck_orders_amount_non_negative", "amount >= 0");
                table.CheckConstraint("ck_orders_finish_time_status", "(status = 1 AND finish_time IS NULL) OR (status IN (2, 3) AND finish_time IS NOT NULL)");
                table.CheckConstraint("ck_orders_status_valid", "status IN (1, 2, 3)");
                table.ForeignKey(
                    name: "fk_orders_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_orders_users_user_id",
                    column: x => x.user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "reservations",
            columns: table => new
            {
                id = table.Column<int>(type: "integer", nullable: false)
                    .Annotation("Npgsql:ValueGenerationStrategy", NpgsqlValueGenerationStrategy.IdentityByDefaultColumn),
                place_id = table.Column<int>(type: "integer", nullable: false),
                reserver_name = table.Column<string>(type: "character varying(100)", maxLength: 100, nullable: false),
                reserve_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reserve_end_time = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                reserve_blocked_until = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                is_active = table.Column<bool>(type: "boolean", nullable: false, defaultValue: true),
                created_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: false),
                created_by_user_id = table.Column<string>(type: "text", nullable: true),
                cancelled_by_user_id = table.Column<string>(type: "text", nullable: true),
                cancelled_at = table.Column<DateTimeOffset>(type: "timestamp with time zone", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_reservations", x => x.id);
                table.CheckConstraint("ck_reservations_valid_range", "reserve_time < reserve_end_time AND reserve_end_time <= reserve_blocked_until");
                table.ForeignKey(
                    name: "fk_reservations_asp_net_users_cancelled_by_user_id",
                    column: x => x.cancelled_by_user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_reservations_asp_net_users_created_by_user_id",
                    column: x => x.created_by_user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_reservations_places_place_id",
                    column: x => x.place_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "schedule_places",
            columns: table => new
            {
                places_id = table.Column<int>(type: "integer", nullable: false),
                schedules_id = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_schedule_places", x => new { x.places_id, x.schedules_id });
                table.ForeignKey(
                    name: "fk_schedule_places_places_places_id",
                    column: x => x.places_id,
                    principalTable: "places",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_schedule_places_schedules_schedules_id",
                    column: x => x.schedules_id,
                    principalTable: "schedules",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "menu_plan_items",
            columns: table => new
            {
                dishes_id = table.Column<int>(type: "integer", nullable: false),
                menu_plans_id = table.Column<int>(type: "integer", nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_menu_plan_items", x => new { x.dishes_id, x.menu_plans_id });
                table.ForeignKey(
                    name: "fk_menu_plan_items_dishes_dishes_id",
                    column: x => x.dishes_id,
                    principalTable: "dishes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_menu_plan_items_menu_plans_menu_plans_id",
                    column: x => x.menu_plans_id,
                    principalTable: "menu_plans",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "order_ingredients_items",
            columns: table => new
            {
                ingredient_id = table.Column<int>(type: "integer", nullable: false),
                order_ingredients_id = table.Column<int>(type: "integer", nullable: false),
                count = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 1m)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_ingredients_items", x => new { x.ingredient_id, x.order_ingredients_id });
                table.CheckConstraint("ck_order_ingredients_items_count_positive", "count > 0");
                table.ForeignKey(
                    name: "fk_order_ingredients_items_ingredients_ingredient_id",
                    column: x => x.ingredient_id,
                    principalTable: "ingredients",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_order_ingredients_items_order_ingredients_order_ingredients",
                    column: x => x.order_ingredients_id,
                    principalTable: "order_ingredients",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateTable(
            name: "recipe_items",
            columns: table => new
            {
                dish_id = table.Column<int>(type: "integer", nullable: false),
                ingredient_id = table.Column<int>(type: "integer", nullable: false),
                quantity = table.Column<decimal>(type: "numeric(12,3)", precision: 12, scale: 3, nullable: false, defaultValue: 1m)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_recipe_items", x => new { x.dish_id, x.ingredient_id });
                table.CheckConstraint("ck_recipe_items_quantity_positive", "quantity > 0");
                table.ForeignKey(
                    name: "fk_recipe_items_dishes_dish_id",
                    column: x => x.dish_id,
                    principalTable: "dishes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
                table.ForeignKey(
                    name: "fk_recipe_items_ingredients_ingredient_id",
                    column: x => x.ingredient_id,
                    principalTable: "ingredients",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
            });

        migrationBuilder.CreateTable(
            name: "order_items",
            columns: table => new
            {
                order_id = table.Column<int>(type: "integer", nullable: false),
                dish_id = table.Column<int>(type: "integer", nullable: false),
                count = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                unit_price = table.Column<decimal>(type: "numeric(18,2)", precision: 18, scale: 2, nullable: false),
                status = table.Column<int>(type: "integer", nullable: false, defaultValue: 1),
                cooker_user_id = table.Column<string>(type: "text", nullable: true),
                xmin = table.Column<uint>(type: "xid", rowVersion: true, nullable: false)
            },
            constraints: table =>
            {
                table.PrimaryKey("pk_order_items", x => new { x.order_id, x.dish_id });
                table.CheckConstraint("ck_order_items_count_positive", "count > 0");
                table.CheckConstraint("ck_order_items_status_valid", "status IN (1, 2, 3)");
                table.CheckConstraint("ck_order_items_unit_price_non_negative", "unit_price >= 0");
                table.ForeignKey(
                    name: "fk_order_items_asp_net_users_cooker_user_id",
                    column: x => x.cooker_user_id,
                    principalTable: "asp_net_users",
                    principalColumn: "id",
                    onDelete: ReferentialAction.SetNull);
                table.ForeignKey(
                    name: "fk_order_items_dishes_dish_id",
                    column: x => x.dish_id,
                    principalTable: "dishes",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Restrict);
                table.ForeignKey(
                    name: "fk_order_items_orders_order_id",
                    column: x => x.order_id,
                    principalTable: "orders",
                    principalColumn: "id",
                    onDelete: ReferentialAction.Cascade);
            });

        migrationBuilder.CreateIndex(
            name: "ix_asp_net_role_claims_role_id",
            table: "asp_net_role_claims",
            column: "role_id");

        migrationBuilder.CreateIndex(
            name: "role_name_index",
            table: "asp_net_roles",
            column: "normalized_name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_asp_net_user_claims_user_id",
            table: "asp_net_user_claims",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_asp_net_user_logins_user_id",
            table: "asp_net_user_logins",
            column: "user_id");

        migrationBuilder.CreateIndex(
            name: "ix_asp_net_user_roles_role_id",
            table: "asp_net_user_roles",
            column: "role_id");

        migrationBuilder.CreateIndex(
            name: "email_index",
            table: "asp_net_users",
            column: "normalized_email",
            unique: true,
            filter: "normalized_email IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "user_name_index",
            table: "asp_net_users",
            column: "normalized_user_name",
            unique: true);

        migrationBuilder.CreateIndex(
            name: "ix_categories_name",
            table: "categories",
            column: "name",
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_categories_normalized_name",
            table: "categories",
            column: "normalized_name",
            unique: true,
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_dish_units_name",
            table: "dish_units",
            column: "name",
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_dish_units_normalized_name",
            table: "dish_units",
            column: "normalized_name",
            unique: true,
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_dishes_category_id",
            table: "dishes",
            column: "category_id");

        migrationBuilder.CreateIndex(
            name: "ix_dishes_dish_unit_id",
            table: "dishes",
            column: "dish_unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_dishes_name",
            table: "dishes",
            column: "name",
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_dishes_normalized_name",
            table: "dishes",
            column: "normalized_name",
            unique: true,
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_ingredient_units_name",
            table: "ingredient_units",
            column: "name",
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_ingredient_units_normalized_name",
            table: "ingredient_units",
            column: "normalized_name",
            unique: true,
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_ingredients_ingredient_unit_id",
            table: "ingredients",
            column: "ingredient_unit_id");

        migrationBuilder.CreateIndex(
            name: "ix_ingredients_name",
            table: "ingredients",
            column: "name",
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_ingredients_normalized_name",
            table: "ingredients",
            column: "normalized_name",
            unique: true,
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_menu_plan_items_menu_plans_id",
            table: "menu_plan_items",
            column: "menu_plans_id");

        migrationBuilder.CreateIndex(
            name: "ix_menu_plans_plan_start_date_plan_end_date",
            table: "menu_plans",
            columns: new[] { "plan_start_date", "plan_end_date" });

        migrationBuilder.CreateIndex(
            name: "ix_order_ingredients_create_date",
            table: "order_ingredients",
            column: "create_date");

        migrationBuilder.CreateIndex(
            name: "ix_order_ingredients_user_id_idempotency_key",
            table: "order_ingredients",
            columns: new[] { "user_id", "idempotency_key" },
            unique: true,
            filter: "idempotency_key IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_order_ingredients_items_order_ingredients_id",
            table: "order_ingredients_items",
            column: "order_ingredients_id");

        migrationBuilder.CreateIndex(
            name: "ix_order_items_cooker_user_id",
            table: "order_items",
            column: "cooker_user_id");

        migrationBuilder.CreateIndex(
            name: "ix_order_items_dish_id",
            table: "order_items",
            column: "dish_id");

        migrationBuilder.CreateIndex(
            name: "ix_order_items_pending_order_id_dish_id",
            table: "order_items",
            columns: new[] { "order_id", "dish_id" },
            filter: "status <> 3");

        migrationBuilder.CreateIndex(
            name: "ix_orders_open_create_time_id",
            table: "orders",
            columns: new[] { "create_time", "id" },
            filter: "status = 1");

        migrationBuilder.CreateIndex(
            name: "ix_orders_place_id",
            table: "orders",
            column: "place_id");

        migrationBuilder.CreateIndex(
            name: "ix_orders_status_create_time_id",
            table: "orders",
            columns: new[] { "status", "create_time", "id" });

        migrationBuilder.CreateIndex(
            name: "ix_orders_user_id_create_time",
            table: "orders",
            columns: new[] { "user_id", "create_time" });

        migrationBuilder.CreateIndex(
            name: "ix_orders_user_id_idempotency_key",
            table: "orders",
            columns: new[] { "user_id", "idempotency_key" },
            unique: true,
            filter: "idempotency_key IS NOT NULL");

        migrationBuilder.CreateIndex(
            name: "ix_places_number",
            table: "places",
            column: "number",
            unique: true,
            filter: "is_archived = false");

        migrationBuilder.CreateIndex(
            name: "ix_recipe_items_ingredient_id",
            table: "recipe_items",
            column: "ingredient_id");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_active_place_end_time",
            table: "reservations",
            columns: new[] { "place_id", "reserve_end_time", "reserve_time" },
            filter: "is_active = true")
            .Annotation("Npgsql:IndexInclude", new[] { "reserver_name" });

        migrationBuilder.CreateIndex(
            name: "ix_reservations_cancelled_by_user_id",
            table: "reservations",
            column: "cancelled_by_user_id");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_created_by_user_id",
            table: "reservations",
            column: "created_by_user_id");

        migrationBuilder.CreateIndex(
            name: "ix_reservations_place_id_is_active_reserve_time",
            table: "reservations",
            columns: new[] { "place_id", "is_active", "reserve_time" });

        migrationBuilder.CreateIndex(
            name: "ix_schedule_places_schedules_id",
            table: "schedule_places",
            column: "schedules_id");

        migrationBuilder.CreateIndex(
            name: "ix_schedules_user_id_working_date",
            table: "schedules",
            columns: new[] { "user_id", "working_date" },
            unique: true);

        migrationBuilder.Sql(
            """
            ALTER TABLE menu_plans
            ADD CONSTRAINT ex_menu_plans_no_overlap
            EXCLUDE USING gist (daterange(plan_start_date, plan_end_date, '[]') WITH &&);
            """);

        migrationBuilder.Sql(
            """
            ALTER TABLE reservations
            ADD CONSTRAINT ex_reservations_no_overlap
            EXCLUDE USING gist (place_id WITH =, tstzrange(reserve_time, reserve_blocked_until, '[)') WITH &&)
            WHERE (is_active = true);
            """);
    }

    /// <inheritdoc />
    protected override void Down(MigrationBuilder migrationBuilder)
    {
        migrationBuilder.DropTable(
            name: "asp_net_role_claims");

        migrationBuilder.DropTable(
            name: "asp_net_user_claims");

        migrationBuilder.DropTable(
            name: "asp_net_user_logins");

        migrationBuilder.DropTable(
            name: "asp_net_user_roles");

        migrationBuilder.DropTable(
            name: "asp_net_user_tokens");

        migrationBuilder.DropTable(
            name: "data_protection_keys");

        migrationBuilder.DropTable(
            name: "menu_plan_items");

        migrationBuilder.DropTable(
            name: "order_ingredients_items");

        migrationBuilder.DropTable(
            name: "order_items");

        migrationBuilder.DropTable(
            name: "recipe_items");

        migrationBuilder.DropTable(
            name: "reservations");

        migrationBuilder.DropTable(
            name: "schedule_places");

        migrationBuilder.DropTable(
            name: "asp_net_roles");

        migrationBuilder.DropTable(
            name: "menu_plans");

        migrationBuilder.DropTable(
            name: "order_ingredients");

        migrationBuilder.DropTable(
            name: "orders");

        migrationBuilder.DropTable(
            name: "dishes");

        migrationBuilder.DropTable(
            name: "ingredients");

        migrationBuilder.DropTable(
            name: "schedules");

        migrationBuilder.DropTable(
            name: "places");

        migrationBuilder.DropTable(
            name: "categories");

        migrationBuilder.DropTable(
            name: "dish_units");

        migrationBuilder.DropTable(
            name: "ingredient_units");

        migrationBuilder.DropTable(
            name: "asp_net_users");

        migrationBuilder.AlterDatabase()
            .OldAnnotation("Npgsql:PostgresExtension:btree_gist", ",,");
    }
}
